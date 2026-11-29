using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using TraceKite.Desktop;

namespace TraceKite.Checks;

internal static partial class Program
{
    private static void CheckPortableUpdate(string output, string package, string guidePack)
    {
        var root = Path.Combine(output, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        using (var archive = ZipFile.OpenRead(package))
            archive.GetEntry("TraceKite/TraceKite.exe")!.ExtractToFile(Path.Combine(root, "TraceKite.exe"));
        var updates = new PortableUpdates(root);
        var original = File.ReadAllBytes(updates.RootExe);
        File.WriteAllText(Path.Combine(root, "user-notes.txt"), "fixture");
        var localData = Path.Combine(root, "workspace");
        var installedGuides = Path.Combine(localData, "guide-cases.json");
        Assert(updates.Redirect() is null && !updates.CanRollback && !updates.RestartPending, "Clean portable installation.");
        Expect<InvalidDataException>(() => updates.Activate(package, new string('0', 64)));
        Assert(updates.Redirect() is null, "Checksum mismatch leaves the launcher unchanged.");
        var hostileZip = Path.Combine(output, Guid.NewGuid().ToString("N") + ".zip");
        using (var archive = ZipFile.Open(hostileZip, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(archive.CreateEntry("TraceKite/../outside.dll").Open()))
                writer.Write("fixture");
        Expect<InvalidDataException>(() => updates.Activate(hostileZip, Digest(hostileZip)));
        Assert(updates.Redirect() is null && !File.Exists(Path.Combine(root, "outside.dll")), "An escaping ZIP path is rejected.");

        var checksum = Digest(package);
        var checksumPath = Path.Combine(root, "package.sha256");
        File.WriteAllText(checksumPath, checksum + " *" + Path.GetFileName(package) + "\r\n");
        Assert(PortableUpdates.ReadChecksum(checksumPath) == checksum &&
            PortableUpdates.ParseChecksum($"SHA256 ({Path.GetFileName(package)}) = {checksum}") == checksum &&
            PortableUpdates.ParseChecksum("SHA-256: " + checksum) == checksum,
            "Raw hash files, standard checksum file formats and labeled values are accepted.");
        Expect<InvalidDataException>(() => PortableUpdates.ParseChecksum(checksum + "\n" + checksum));
        Expect<InvalidDataException>(() => PortableUpdates.ParseChecksum(checksum[..63]));
        Assert(updates.Activate(package, checksum) && updates.Redirect() is { } && updates.RestartPending && updates.CanRollback,
            "The release ZIP activates a payload in the current installation.");
        Assert(updates.GetStatus() is { Selected: { Length: > 0 }, RestartPending: true }, "The status identifies the version pending restart.");
        var running = new PortableUpdates(Path.GetDirectoryName(updates.Redirect())! + Path.DirectorySeparatorChar);
        Assert(running.Root == root && running.Redirect() is null && !running.RestartPending && running.CanRollback,
            "The root launcher resolves the payload and the payload does not redirect again.");
        Assert(!running.Activate(package, checksum), "Applying the same package does not replace the active payload.");
        running.Rollback();
        Assert(updates.Redirect() is null && running.RestartPending && File.ReadAllBytes(updates.RootExe).SequenceEqual(original) &&
            File.ReadAllText(Path.Combine(root, "user-notes.txt")) == "fixture", "Rollback preserves the root executable and unrelated files.");
        updates.Rollback();
        Assert(updates.Redirect() is string active && File.Exists(active), "The previous payload can be selected again.");

        var bundled = CommunityGuides.Load(installedGuides);
        CommunityGuides incoming;
        using (var stream = File.OpenRead(guidePack)) incoming = CommunityGuides.Read(stream);
        Assert(bundled.Cases.Length == 10 && incoming.Revision > bundled.Revision && incoming.Cases.Length > bundled.Cases.Length,
            "The delivered guide update extends the bundled case collection.");
        Assert(incoming.TrySaveNewer(installedGuides) && !bundled.TrySaveNewer(installedGuides) &&
            CommunityGuides.Load(installedGuides).Revision == incoming.Revision, "An imported guide revision persists and an older revision is rejected.");
        var allowed = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        using var invalid = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(
            incoming with { Cases = [incoming.Cases[0] with { Source = "https://community.checkpoint.com.example.com/t5/board/topic/td-p/1" }] }, allowed));
        Expect<InvalidDataException>(() => CommunityGuides.Read(invalid));
        using var executable = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            """{"schema":1,"revision":100,"cases":[{"command":"not allowed"}]}"""));
        Expect<InvalidDataException>(() => CommunityGuides.Read(executable));
        Assert(CommunityGuides.Load(installedGuides).Revision == incoming.Revision, "Invalid incoming content leaves existing guides in use.");
        Console.WriteLine("PASS: release ZIP verification, staging, launcher redirect, rollback, digest/path rejection and guide import.");
    }

    private static string Digest(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
