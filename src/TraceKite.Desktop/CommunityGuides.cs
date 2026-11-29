using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace TraceKite.Desktop;

internal sealed record CommunityCase(string Id, string Workflow, string Title, string Symptom,
    string Check, string Outcome, string Source);

internal sealed record CommunityGuides(int Schema, int Revision, CommunityCase[] Cases)
{
    private const int MaxBytes = 512 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    internal static CommunityGuides LoadBundled()
    {
        using var stream = typeof(CommunityGuides).Assembly.GetManifestResourceStream("TraceKite.CheckMates")!;
        return Read(stream);
    }

    internal static CommunityGuides Load(string path) => Load(path, out _);

    internal static CommunityGuides Load(string path, out bool invalidLocalPack)
    {
        var bundled = LoadBundled();
        invalidLocalPack = false;
        if (!File.Exists(path)) return bundled;
        try
        {
            using var stream = File.OpenRead(path);
            var local = Read(stream);
            return local.Revision > bundled.Revision ? local : bundled;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            invalidLocalPack = true;
            return bundled;
        }
    }

    internal static CommunityGuides Read(Stream stream)
    {
        if (stream.Length is <= 0 or > MaxBytes)
            throw new InvalidDataException("Rehber dosyası boş veya 512 KiB sınırını aşıyor.");
        CommunityGuides? pack;
        try { pack = JsonSerializer.Deserialize<CommunityGuides>(stream, Json); }
        catch (JsonException exception) { throw new InvalidDataException("Rehber dosyasının biçimi geçersiz.", exception); }
        if (pack is not { Schema: 1, Revision: > 0, Cases.Length: > 0 and <= 250 })
            throw new InvalidDataException("Rehber paketinin şeması, revizyonu veya vaka sayısı geçersiz.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var workflows = TriageWorkflow.All.Select(flow => flow.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var item in pack.Cases)
        {
            if (item is null || !Fits(item.Id, 48) || !Regex.IsMatch(item.Id, "^[a-z0-9-]+$") || !ids.Add(item.Id) ||
                !workflows.Contains(item.Workflow) || !Fits(item.Title, 130) || !Fits(item.Symptom, 440) ||
                !Fits(item.Check, 630) || !Fits(item.Outcome, 440) || !Fits(item.Source, 340) ||
                !ValidSource(item.Source) || !sources.Add(item.Source))
                throw new InvalidDataException("Rehberde geçersiz veya yinelenen vaka var.");
        }
        return pack;
    }

    internal bool TrySaveNewer(string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var gate = new FileStream(target + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (Revision <= Load(target).Revision) return false;
        var data = JsonSerializer.SerializeToUtf8Bytes(this, Json);
        if (data.Length > MaxBytes) throw new InvalidDataException("Rehber dosyası 512 KiB sınırını aşıyor.");
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, data);
            File.Move(temporary, target, overwrite: true);
        }
        finally { File.Delete(temporary); }
        return true;
    }

    private static bool Fits(string? value, int max) =>
        value is { Length: > 0 } && value.Length <= max && !string.IsNullOrWhiteSpace(value) &&
        !value.Any(char.IsControl);

    private static bool ValidSource(string source) => Regex.IsMatch(source,
        @"\Ahttps://community\.checkpoint\.com/t5/[A-Za-z0-9_-]+/[A-Za-z0-9_-]+/(td-p|m-p)/[0-9]{1,12}\z",
        RegexOptions.CultureInvariant);
}
