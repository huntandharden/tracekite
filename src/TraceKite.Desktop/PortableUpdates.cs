using System.Diagnostics;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TraceKite.Desktop;

internal sealed class PortableUpdates
{
    private const string StoreName = ".tracekite-updates";
    private const string ExeName = "TraceKite.exe";
    private const string Bootstrap = "root";
    private const long MaxArchiveBytes = 100 * 1024 * 1024;
    private const long MaxPayloadBytes = 200 * 1024 * 1024;
    internal const int MaxChecksumLength = 4096;
    private static readonly HashSet<string> Required = new(StringComparer.OrdinalIgnoreCase)
    {
        ExeName, "TraceKite.dll", "TraceKite.deps.json", "TraceKite.runtimeconfig.json",
        "TraceKite.Application.dll", "TraceKite.Domain.dll", "TraceKite.Infrastructure.dll",
        "Renci.SshNet.dll", "BouncyCastle.Cryptography.dll", "Microsoft.Extensions.Logging.Abstractions.dll",
        "Microsoft.Extensions.DependencyInjection.Abstractions.dll", "Microsoft.Web.WebView2.Wpf.dll", "Microsoft.Web.WebView2.Core.dll",
        "TerminalAssets/index.html", "TerminalAssets/terminal.css", "TerminalAssets/terminal.js",
        "TerminalAssets/brand.png", "TerminalAssets/workbench.html", "TerminalAssets/workbench.css",
        "TerminalAssets/workbench.js", "TerminalAssets/workbench-triage.js", "TerminalAssets/workbench-terminal.js",
        "TerminalAssets/workbench-language.js", "TerminalAssets/workbench-triage-en.js",
        "TerminalAssets/vendor/xterm.js", "TerminalAssets/vendor/xterm.css", "TerminalAssets/vendor/addon-fit.js",
        "runtimes/win-x64/native/WebView2Loader.dll"
    };
    private readonly string store;
    private readonly string pointer;
    private readonly string runningId;

    internal PortableUpdates(string directory)
    {
        var deployed = new DirectoryInfo(Path.GetFullPath(directory));
        bool deployedFromStore = IsId(deployed.Name) && deployed.Parent?.Name == StoreName &&
            deployed.Parent.Parent is not null;
        Root = deployedFromStore ? deployed.Parent!.Parent!.FullName : deployed.FullName;
        runningId = deployedFromStore ? deployed.Name : Bootstrap;
        store = Path.Combine(Root, StoreName);
        pointer = Path.Combine(store, "active.json");
    }

    internal string Root { get; }
    internal string RootExe => Path.Combine(Root, ExeName);

    internal string? Redirect()
    {
        var current = Inspect().Current;
        return runningId == Bootstrap && current != Bootstrap ? ExePath(current) : null;
    }

    internal bool CanRollback => Inspect().Previous is not null;
    internal bool RestartPending => Inspect().Current != runningId;

    internal (string? Running, string? Selected, bool CanRollback, bool RestartPending) GetStatus()
    {
        var selection = Inspect();
        string? running = ReadVersion(runningId);
        string? selected = selection.Current == runningId ? running : ReadVersion(selection.Current);
        return (running, selected, selection.Previous is not null, selection.Current != runningId);
    }

    internal static string ReadChecksum(string file)
    {
        using var stream = File.OpenRead(file);
        if (stream.Length > MaxChecksumLength)
            throw new InvalidDataException("SHA-256 dosyası en fazla 4 KiB olabilir.");
        using var reader = new StreamReader(stream);
        return ParseChecksum(reader.ReadToEnd());
    }

    internal static string ParseChecksum(string text)
    {
        if (text.Length == 0)
            throw new InvalidDataException("Önce SHA-256 dosyasını seç veya güvenilir kaynaktaki değeri yapıştır.");
        var line = text.Trim().TrimStart('\uFEFF').Trim();
        const string formats =
            @"\A(?:(?:SHA-?256[ \t]*(?:\([^\r\n]+\)[ \t]*)?[:=][ \t]*)?(?<digest>[0-9a-f]{64})|" +
            @"(?<digest>[0-9a-f]{64})(?:[ \t]{2,}\*?|[ \t]+\*)[^\s][^\r\n]*)\z";
        var match = Regex.Match(line, formats, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success)
            throw new InvalidDataException("SHA-256 değeri okunamadı. Pakete ait .sha256 dosyasını veya 64 karakterlik değeri kullan.");
        return match.Groups["digest"].Value;
    }

    internal bool Activate(string file, string expectedHash)
    {
        expectedHash = ParseChecksum(expectedHash);
        using var input = File.OpenRead(file);
        if (input.Length is <= 0 or > MaxArchiveBytes)
            throw new InvalidDataException("ZIP dosyası boş veya 100 MiB sınırını aşıyor.");
        var digest = Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
        if (!digest.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Seçilen ZIP’in SHA-256 değeri eşleşmedi. Aynı pakete ait ZIP ve .sha256 dosyasını seç.");
        using var gate = AcquireLock();
        var selection = Inspect();
        if (selection.Current.EndsWith(digest, StringComparison.Ordinal)) return false;
        input.Position = 0;
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        var files = ReadEntries(zip);
        var candidate = Path.Combine(store, digest);
        // A reused digest gets a fresh directory so a failed write cannot alter an earlier payload.
        var id = Directory.Exists(candidate) ? Guid.NewGuid().ToString("N") + digest : digest;
        candidate = Path.Combine(store, id);
        Directory.CreateDirectory(candidate);
        bool activated = false;
        try
        {
            foreach (var (relative, entry) in files)
            {
                var target = Path.Combine(candidate, relative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var output = new FileStream(target, FileMode.CreateNew);
                using var entryData = entry.Open();
                CopyEntry(entryData, output, entry.Length);
            }
            var version = FileVersionInfo.GetVersionInfo(ExePath(id));
            var assemblyVersion = FileVersionInfo.GetVersionInfo(Path.Combine(candidate, "TraceKite.dll"));
            if (version.ProductName != "TraceKite" || assemblyVersion.ProductName != "TraceKite" ||
                version.FileVersion != assemblyVersion.FileVersion ||
                !Version.TryParse((version.ProductVersion ?? "").Split('+')[0], out var release) || release < new Version(1, 0))
                throw new InvalidDataException("Paket geçerli bir TraceKite sürümü içermiyor.");
            WriteSelection(new(id, selection.Current));
            activated = true;
        }
        finally
        {
            var boundary = Path.TrimEndingDirectorySeparator(Path.GetFullPath(store)) + Path.DirectorySeparatorChar;
            var resolved = Path.GetFullPath(candidate);
            if (!activated && resolved.StartsWith(boundary, StringComparison.OrdinalIgnoreCase) && IsId(Path.GetFileName(resolved)))
                Directory.Delete(resolved, recursive: true);
        }
        return true;
    }

    internal void Rollback()
    {
        using var gate = AcquireLock();
        var selection = Inspect();
        if (selection.Previous is not { } previous)
            throw new InvalidDataException("Geri dönülebilecek bir kurulum bulunamadı.");
        WriteSelection(new(previous, selection.Current));
    }

    internal static void MigratePreview(string folder, string package, string checksum)
    {
        var installation = new PortableUpdates(folder);
        var info = FileVersionInfo.GetVersionInfo(installation.RootExe);
        if (info.ProductName != "TraceKite" || info.FileMajorPart != 2 || info.FileMinorPart != 3)
            throw new InvalidDataException("Expected an existing TraceKite 2.3 preview folder containing TraceKite.exe.");
        installation.Activate(package, ReadChecksum(checksum));
    }

    internal static void Start(string exe) => Process.Start(new ProcessStartInfo(exe)
    {
        UseShellExecute = false,
        WorkingDirectory = Path.GetDirectoryName(exe)!
    });

    private static Dictionary<string, ZipArchiveEntry> ReadEntries(ZipArchive zip)
    {
        var files = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        long size = 0;
        if (zip.Entries.Count is < 1 or > 256) throw InvalidArchive();
        foreach (var entry in zip.Entries)
        {
            const string prefix = "TraceKite/";
            var name = entry.FullName;
            uint attributes = unchecked((uint)entry.ExternalAttributes);
            uint kind = attributes >> 28;
            if (!name.StartsWith(prefix, StringComparison.Ordinal) || (attributes & 0x400) != 0)
                throw InvalidArchive();
            var relative = name[prefix.Length..];
            if (name.EndsWith('/'))
            {
                if (kind is not (0 or 4) || entry.Length != 0 ||
                    relative.Length > 0 && !AllowedDirectory(relative[..^1])) throw InvalidArchive();
                continue;
            }
            if (kind is not (0 or 8) || !AllowedFile(relative) || !files.TryAdd(relative, entry) ||
                entry.Length <= 0 || entry.Length > MaxPayloadBytes - size)
                throw InvalidArchive();
            size += entry.Length;
        }
        if (!Required.IsSubsetOf(files.Keys)) throw InvalidArchive();
        return files;
    }

    private static bool AllowedDirectory(string name) => name is "TerminalAssets" or "TerminalAssets/vendor" or "runtimes" ||
        Regex.IsMatch(name, @"\Aruntimes/win-(x86|x64|arm64)(/native)?\z");

    private static bool AllowedFile(string name) =>
        Regex.IsMatch(name, @"\A(TraceKite\.exe|[A-Za-z0-9_.-]{1,100}\.dll|TraceKite\.(deps|runtimeconfig)\.json)\z") &&
        !Regex.IsMatch(name, @"\A(\.|AUX\.|CON\.|NUL\.|PRN\.|COM[0-9]\.|LPT[0-9]\.)", RegexOptions.IgnoreCase) ||
        Regex.IsMatch(name, @"\ATerminalAssets/(vendor/)?[A-Za-z0-9_-]{1,64}\.(html|js|css|png|LICENSE)\z") ||
        Regex.IsMatch(name, @"\Aruntimes/win-(x86|x64|arm64)/native/WebView2Loader\.dll\z");

    private static void CopyEntry(Stream input, Stream output, long length)
    {
        var buffer = new byte[81920];
        int read;
        while ((read = input.Read(buffer)) != 0)
        {
            length -= read;
            if (length < 0) throw InvalidArchive();
            output.Write(buffer, 0, read);
        }
        if (length != 0) throw InvalidArchive();
    }

    private FileStream AcquireLock()
    {
        if (!File.Exists(RootExe) || IsReparse(Root) || IsReparse(RootExe) || IsReparse(store))
            throw new InvalidDataException("Güncellemeyi TraceKite’ın yazılabilir portable klasöründen aç.");
        Directory.CreateDirectory(store);
        var lockPath = Path.Combine(store, "update.lock");
        if (IsReparse(lockPath)) throw new InvalidDataException("Güncelleme kilidi güvenli bir dosya değil.");
        return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private Selection Inspect()
    {
        try
        {
            if (!File.Exists(pointer) || IsReparse(store) || IsReparse(pointer)) return new(Bootstrap, null);
            using var stream = new FileStream(pointer, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > 1024) return new(Bootstrap, null);
            var selection = JsonSerializer.Deserialize<Selection>(stream);
            if (!Available(selection?.Current)) return new(Available(selection?.Previous) ? selection!.Previous! : Bootstrap, null);
            return selection! with { Previous = Available(selection.Previous) && selection.Previous != selection.Current ? selection.Previous : null };
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return new(Bootstrap, null);
        }
    }

    private bool Available(string? id) => id == Bootstrap ||
        IsId(id) && !IsReparse(Path.Combine(store, id!)) && File.Exists(ExePath(id!)) && !IsReparse(ExePath(id!));

    private static bool IsId(string? id) => id is { Length: 64 or 96 } && id.All(c => char.IsAsciiHexDigitLower(c));
    private string ExePath(string id) => id == Bootstrap ? RootExe : Path.Combine(store, id, ExeName);

    private string? ReadVersion(string id)
    {
        try { return FileVersionInfo.GetVersionInfo(ExePath(id)).ProductVersion?.Split('+')[0]; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception)
        { return null; }
    }

    private static bool IsReparse(string path) =>
        (File.Exists(path) || Directory.Exists(path)) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
    private static InvalidDataException InvalidArchive() => new("ZIP geçersiz veya beklenen TraceKite dosyaları eksik.");

    private void WriteSelection(Selection selection)
    {
        var temporary = pointer + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(selection));
            File.Move(temporary, pointer, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private sealed record Selection(string Current, string? Previous);
}
