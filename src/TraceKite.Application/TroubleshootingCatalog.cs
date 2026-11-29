using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace TraceKite.Application;

public enum GaiaReadOperation
{
    Version, Uptime, Interfaces, Routes, DnsPrimary, NtpServers, Hardware, Sensors,
    BackupStatus, Backups, ClusterState, ClusterInterfaces, ClusterPnotes, Watchdog,
    Cpu, Memory, Disk, FirewallPolicy, LogConnection, IkeStatistics, ClusterStatistics,
    Blades, IpsStatistics, ManagementLogServer
}

public static class GaiaReadOperations
{
    public static string Command(GaiaReadOperation operation) => operation switch
    {
        GaiaReadOperation.Version => "show version all",
        GaiaReadOperation.Uptime => "show uptime",
        GaiaReadOperation.Interfaces => "show interfaces all",
        GaiaReadOperation.Routes => "show route",
        GaiaReadOperation.DnsPrimary => "show dns primary",
        GaiaReadOperation.NtpServers => "show ntp servers",
        GaiaReadOperation.Hardware => "show asset all",
        GaiaReadOperation.Sensors => "cpstat os -f sensors",
        GaiaReadOperation.BackupStatus => "show backup status",
        GaiaReadOperation.Backups => "show backups",
        GaiaReadOperation.ClusterState => "show cluster state",
        GaiaReadOperation.ClusterInterfaces => "show cluster members interfaces all",
        GaiaReadOperation.ClusterPnotes => "show cluster members pnotes all",
        GaiaReadOperation.Watchdog => "cpwd_admin list",
        GaiaReadOperation.Cpu => "cpstat os -f cpu",
        GaiaReadOperation.Memory => "cpstat os -f memory",
        GaiaReadOperation.Disk => "cpstat os -f disk",
        GaiaReadOperation.FirewallPolicy => "cpstat fw -f policy",
        GaiaReadOperation.LogConnection => "cpstat fw -f log_connection",
        GaiaReadOperation.IkeStatistics => "cpstat vpn -f IKE",
        GaiaReadOperation.ClusterStatistics => "cpstat ha -f all",
        GaiaReadOperation.Blades => "cpstat blades",
        GaiaReadOperation.IpsStatistics => "cpstat ips -f statistics",
        GaiaReadOperation.ManagementLogServer => "cpstat mg -f log_server",
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };
}

public enum PerformanceUse { Guide, ReadOnly, Manual, Historical, ChangeReview, NeighborDevice }

public sealed record PerformanceEvidence(int Chapter, string Pages, PerformanceUse Use,
    GaiaShellMode? Shell = null, string[]? RelatedCommands = null)
{
    public const string Edition = "Max Power · 2015";
    public string Citation
    {
        get
        {
            string pdf = string.Join(", ", Pages.Split(", ").Select(range => string.Join("–",
                range.Split('–').Select(page => (int.Parse(page, System.Globalization.CultureInfo.InvariantCulture) + 27)
                    .ToString(System.Globalization.CultureInfo.InvariantCulture)))));
            return $"{Edition} · Bölüm {Chapter} · Kitap s. {Pages} · PDF s. {pdf}";
        }
    }

    internal bool HasValidPages() => Pages.Split(", ").All(range =>
    {
        string[] ends = range.Split('–');
        return ends.Length is 1 or 2 &&
            int.TryParse(ends[0], out int first) && first is >= 1 and <= 318 &&
            (ends.Length == 1 || int.TryParse(ends[1], out int last) && last >= first && last <= 318);
    });
}

public sealed record TroubleshootingEntry(string Id, string Category, string Version, string Title,
    string Description, string? Source, GaiaReadOperation? Operation, string? ReferenceCommand,
    string? WorkbookCell = null, GaiaShellMode? WorkbookMode = null, PerformanceEvidence? Performance = null)
{
    public string Command => Operation is { } operation ? GaiaReadOperations.Command(operation) : ReferenceCommand ?? "";
    public GaiaSessionQuery? Query => Operation is { } operation ? GaiaSessionQuery.FromOperation(operation)
        : Performance is { Use: PerformanceUse.ReadOnly, Shell: { } shell } ? GaiaSessionQuery.FromPerformance(Command, shell)
        : WorkbookCell is not null ? GaiaSessionQuery.FromWorkbook(Command, WorkbookMode) : null;
    public GaiaShellMode? ShellMode => Query?.Mode ?? (Performance is not null ? Performance.Shell : WorkbookMode ?? GaiaSessionQuery.ReferenceMode(Command));
    public string Mode => Query?.Mode switch
    {
        GaiaShellMode.Expert => "Expert · Salt okuma",
        GaiaShellMode.Clish => "Gaia Clish · Salt okuma",
        _ when Performance is { } evidence => evidence.Use switch
        {
            PerformanceUse.Manual => $"{evidence.Shell} · Elle tanılama",
            PerformanceUse.Historical => "Tarihî referans",
            PerformanceUse.ChangeReview => "Değişiklik değerlendirmesi",
            PerformanceUse.NeighborDevice => "Harici cihaz veya istemci",
            _ => "Performans rehberi"
        },
        _ => ShellMode switch
        {
            GaiaShellMode.Clish => "Clish · İnceleyerek kullan",
            GaiaShellMode.Expert => "Expert · İnceleyerek kullan",
            _ => WorkbookCell is null ? "Üretici rehberi" : "Çalışma kitabı · Kabuk belirtilmemiş"
        }
    };
    public string Provenance => Performance?.Citation ?? (WorkbookCell is null ? "" : "Check Point Komutlar-ek.xlsx · " + WorkbookCell);
    public bool HasUsableCommand => !string.IsNullOrWhiteSpace(Command) && !Command.StartsWith("[Kimlik bilgisi", StringComparison.Ordinal) &&
        (Performance is null || Performance.Use is PerformanceUse.ReadOnly or PerformanceUse.Manual);
    public string Purpose => WorkbookCell is null ? Description : WorkbookCommandPurpose.Describe(Command, Title);
}

public static partial class TroubleshootingCatalog
{
    public static IReadOnlyList<TroubleshootingEntry> Entries { get; } = Load();

    private static IReadOnlyList<TroubleshootingEntry> Load()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
        };
        var existing = ReadEntries("TraceKite.Troubleshooting.json", options)
            .Concat(ReadEntries("TraceKite.Workbook.json", options)).ToArray();
        var performance = ReadEntries("TraceKite.MaxPower.json", options);
        var commands = existing.Where(row => row.Command.Length != 0)
            .Select(row => NormalizeCommand(row.Command)).ToHashSet(StringComparer.Ordinal);
        foreach (var entry in performance)
        {
            if (entry.Performance is not { } evidence || entry.Operation is not null || entry.WorkbookCell is not null ||
                entry.Version != PerformanceEvidence.Edition || evidence.Chapter is < 1 or > 10 || !evidence.HasValidPages() ||
                evidence.Use == PerformanceUse.ReadOnly && entry.Query is null ||
                evidence.Use == PerformanceUse.Manual && (evidence.Shell is null || string.IsNullOrWhiteSpace(entry.Command) || entry.Command.Any(char.IsControl)) ||
                evidence.RelatedCommands?.Any(command => !commands.Contains(NormalizeCommand(command))) == true)
                throw new InvalidDataException($"Invalid performance evidence: {entry.Id}");
        }
        foreach (var entry in performance.Where(entry => entry.Command.Length != 0))
            if (!commands.Add(NormalizeCommand(entry.Command)))
                throw new InvalidDataException($"Duplicate performance command: {entry.Id}");
        var entries = existing.Concat(performance).ToArray();
        foreach (var entry in entries)
        {
            if ((entry.Source is not null || entry.WorkbookCell is null && entry.Performance is null) &&
                (!Uri.TryCreate(entry.Source, UriKind.Absolute, out var source) ||
                source.Scheme != "https" || source.Host is not ("sc1.checkpoint.com" or "support.checkpoint.com" or "www.checkpoint.com")))
                throw new InvalidDataException("Unexpected source in the troubleshooting catalog.");
            if (entry.Operation is not null)
                _ = entry.Command;
        }
        if (entries.DistinctBy(entry => entry.Id).Count() != entries.Length)
            throw new InvalidDataException("Duplicate troubleshooting catalog entry.");
        return Array.AsReadOnly(entries);
    }

    internal static string NormalizeCommand(string command) =>
        string.Join(" ", command.Replace('–', '-').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static TroubleshootingEntry[] ReadEntries(string name, JsonSerializerOptions options)
    {
        using var stream = typeof(TroubleshootingCatalog).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidDataException("The troubleshooting catalog is missing.");
        return JsonSerializer.Deserialize<TroubleshootingEntry[]>(stream, options)
            ?? throw new InvalidDataException("The troubleshooting catalog is empty.");
    }

    public static string CleanOutput(string output)
    {
        var withoutSequences = EscapeSequences().Replace(output, "");
        return new string(withoutSequences.Where(character => character is '\r' or '\n' or '\t' ||
            !char.IsControl(character) && char.GetUnicodeCategory(character) !=
            System.Globalization.UnicodeCategory.Format).ToArray());
    }

    [GeneratedRegex(@"\x1B(?:\[[0-?]*[ -/]*[@-~]|\][^\x07\x1B]*(?:\x07|\x1B\\)|[PX^_][^\x1B]*\x1B\\|[ -/]+[0-~]|[78DEHMNc=>])")]
    private static partial Regex EscapeSequences();
}
