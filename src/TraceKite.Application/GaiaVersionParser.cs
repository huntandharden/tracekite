using System.Text.RegularExpressions;
using TraceKite.Domain;

namespace TraceKite.Application;

public static partial class GaiaVersionParser
{
    public static GaiaVersion Parse(string output)
    {
        var fields = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in output.Split('\n'))
        {
            var match = VersionLine().Match(line.TrimEnd('\r'));
            if (!match.Success)
                continue;

            var name = match.Groups["name"].Value;
            var value = match.Groups["value"].Value.Trim();
            if (!fields.TryAdd(name, value))
                fields[name] = null;
        }

        var product = Product().Match(fields.GetValueOrDefault("Product version") ?? "");
        return new GaiaVersion(
            product.Success ? product.Groups["release"].Value : null,
            Match(fields, "OS build", Build()),
            Match(fields, "OS kernel version", Kernel()),
            Match(fields, "OS edition", Edition()));
    }

    private static string? Match(Dictionary<string, string?> fields, string key, Regex format) =>
        fields.GetValueOrDefault(key) is string value && format.IsMatch(value) ? value : null;

    [GeneratedRegex(@"\A[ \t]*(?<name>Product version|OS build|OS kernel version|OS edition)(?:[ \t]*:[ \t]*|[ \t]+)(?<value>[^\r\n]{1,128})\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionLine();

    [GeneratedRegex(@"\ACheck Point Gaia (?<release>R[0-9]{2}(?:\.[0-9]{1,3}){0,2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex Product();

    [GeneratedRegex(@"\A[0-9]{1,10}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Build();

    [GeneratedRegex(@"\A[0-9][A-Za-z0-9._+~-]{0,95}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Kernel();

    [GeneratedRegex(@"\A(?:32|64)-bit\z", RegexOptions.CultureInvariant)]
    private static partial Regex Edition();
}
