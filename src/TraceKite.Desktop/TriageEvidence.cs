using System.Globalization;

namespace TraceKite.Desktop;

internal static class TriageEvidence
{
    private static readonly string[] Fields = ["RX-ERR", "RX-DRP", "RX-OVR"];

    internal static string Compare(DiagnosticRun? first, DiagnosticRun? second)
    {
        if (first is null || second is null || first.Status != "Çıktı alındı" || second.Status != "Çıktı alındı" ||
            first.Command != "netstat -ni" || second.Command != first.Command || first.DeviceId != second.DeviceId ||
            first.Host != second.Host || first.Port != second.Port || first.Time >= second.Time)
            return "";

        var before = ReadNicCounters(first.Output);
        var after = ReadNicCounters(second.Output);
        var comparisons = new List<string>();
        foreach (var (name, current) in after)
        {
            if (!before.TryGetValue(name, out var original)) continue;
            if (current.Where((value, i) => value < original[i]).Any())
            {
                comparisons.Add($"{name} · Sayaç azalmış. Yeniden başlama veya sayaç sıfırlaması olası.");
                continue;
            }
            comparisons.Add($"{name} · " + string.Join(" · ", Fields.Select((label, i) =>
                $"{label} +{(current[i] - original[i]).ToString("N0", CultureInfo.CurrentCulture)}")));
        }
        return comparisons.Count == 0 ? "Bu iki çıktıda eşleştirilebilen RX sayaçları bulunamadı. Ham örnekleri incele." :
            string.Join("\n", comparisons.Take(20)) + (comparisons.Count > 20 ? "\nDiğer arayüzler ham çıktıda." : "");
    }

    private static Dictionary<string, ulong[]> ReadNicCounters(string output)
    {
        var values = new Dictionary<string, ulong[]>(StringComparer.Ordinal);
        int nameIndex = -1;
        int[] indexes = [];
        foreach (string line in output.Split('\n'))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            int candidateIndex = Array.IndexOf(parts, "Iface");
            if (candidateIndex >= 0)
            {
                nameIndex = candidateIndex;
                indexes = Fields.Select(field => Array.IndexOf(parts, field)).ToArray();
                if (indexes.Any(index => index < 0)) return values;
                continue;
            }
            if (nameIndex < 0 || nameIndex >= parts.Length || indexes.Any(index => index >= parts.Length)) continue;
            var counters = new ulong[Fields.Length];
            if (indexes.Select((index, i) => ulong.TryParse(parts[index], NumberStyles.None, CultureInfo.InvariantCulture, out counters[i])).All(valid => valid))
                values.TryAdd(parts[nameIndex], counters);
        }
        return values;
    }
}
