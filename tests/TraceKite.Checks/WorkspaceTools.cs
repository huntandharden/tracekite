using System.IO;
using System.Security;
using TraceKite.Application;
using TraceKite.Domain;
using TraceKite.Infrastructure;

namespace TraceKite.Checks;

internal static partial class Program
{
    private sealed class FixtureTransfer : IGaiaFileTransfer
    {
        public DeviceProfile? Target { get; private set; }
        public bool ReceivedSessionCredential { get; private set; }

        public async Task TransferFileAsync(DeviceProfile profile, SecureString credential, GaiaTransferProtocol protocol, string remote,
            Stream local, bool upload, IProgress<long> progress, CancellationToken cancellationToken)
        {
            Assert(protocol == GaiaTransferProtocol.Scp && remote == "/var/log/fixture.pcap" && !upload &&
                profile.HostPublicKey.Length > 0, "File actions use the expected protocol, path and pinned key.");
            Target = profile;
            ReceivedSessionCredential = credential.Length > 0;
            await local.WriteAsync(CreatePcap(), cancellationToken);
        }
    }

    private static readonly byte[] TestPacket = Convert.FromHexString(
        "00112233445566778899aabb0800" +
        "450000280001000040060000c0000201c6336402" +
        "c00101bb00000001000000005002010000000000");

    private static byte[] CreatePcap()
    {
        using var capture = new MemoryStream();
        using var write = new BinaryWriter(capture);
        write.Write(0xa1b2c3d4u);
        write.Write((ushort)2);
        write.Write((ushort)4);
        write.Write(0L);
        write.Write(65535u);
        write.Write(1u);
        write.Write(1u);
        write.Write(123456u);
        write.Write(TestPacket.Length);
        write.Write(TestPacket.Length);
        write.Write(TestPacket);
        return capture.ToArray();
    }

    private static byte[] CreatePcapNg()
    {
        using var capture = new MemoryStream();
        using var write = new BinaryWriter(capture);
        write.Write(0x0a0d0d0a);
        write.Write(28);
        write.Write(0x1a2b3c4d);
        write.Write((ushort)1);
        write.Write((ushort)0);
        write.Write(-1L);
        write.Write(28);
        write.Write(1);
        write.Write(32);
        write.Write((ushort)1);
        write.Write((ushort)0);
        write.Write(65535);
        write.Write((ushort)9);
        write.Write((ushort)1);
        write.Write(9);
        write.Write(0);
        write.Write(32);
        write.Write(6);
        write.Write(88);
        write.Write(0);
        write.Write(0);
        write.Write(1123456000u);
        write.Write(TestPacket.Length);
        write.Write(TestPacket.Length);
        write.Write(TestPacket);
        write.Write((ushort)0);
        write.Write(88);
        return capture.ToArray();
    }

    private static void CheckPacketCaptures()
    {
        foreach (var (format, bytes) in new[] { ("PCAP", CreatePcap()), ("PCAPNG", CreatePcapNg()) })
        {
            using var stream = new MemoryStream(bytes);
            var capture = PacketCapture.Read(stream);
            Assert(capture.Format == format && capture.Packets.Single() is
                { Source: "192.0.2.1", Destination: "198.51.100.2", Protocol: "TCP", Info: "49153 → 443 SYN", Time: "00:00:01.123456" } &&
                capture.Packets[0].Describe().Contains("00 11 22 33"), "Packet decoding shows addresses, ports, flags, timestamps and hex.");
            using var truncated = new MemoryStream(bytes[..^1]);
            try
            {
                PacketCapture.Read(truncated);
                throw new Exception("A truncated packet file was accepted.");
            }
            catch (Exception exception) when (exception is InvalidDataException or EndOfStreamException) { }
        }
        try
        {
            ModelReviewClient.ValidateEndpoint("http://model.example/v1/chat/completions");
            throw new Exception("A remote plaintext model endpoint was accepted.");
        }
        catch (ArgumentException) { }
        Assert(TroubleshootingCatalog.Entries.Any(entry => entry.Command == "fw monitor" && entry.ShellMode == GaiaShellMode.Expert && entry.Query is null),
            "Shell classification does not change availability for immediate execution.");
        Console.WriteLine("PASS: PCAP and PCAPNG decode, truncated capture rejection, model endpoint validation and catalog classification.");
    }

    private static async Task<int> CheckTransferLoopbackAsync(int port, string hostKey, GaiaTransferProtocol protocol)
    {
        var profile = DeviceProfile.Create(Guid.NewGuid(), "File fixture", "127.0.0.1", port, "fixture", hostKey, SshAuthentication.Password);
        using var password = new SecureString();
        foreach (char value in "fixture-password") password.AppendChar(value);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var reader = new SshGaiaVersionReader();
        var bytes = CreatePcap();
        using var input = new MemoryStream(bytes);
        using var output = new MemoryStream();
        var progress = new Progress<long>();
        const string remote = "/fixtures/test data.pcap";
        await reader.TransferFileAsync(profile, password, protocol, remote, input, true, progress, timeout.Token);
        if (protocol == GaiaTransferProtocol.Sftp)
        {
            input.Position = 0;
            try
            {
                await reader.TransferFileAsync(profile, password, protocol, remote, input, true, progress, timeout.Token);
                throw new Exception("SFTP overwrote a preexisting target.");
            }
            catch (IOException exception) when (exception.Message.Contains("zaten var")) { }
        }
        await reader.TransferFileAsync(profile, password, protocol, remote, output, false, progress, timeout.Token);
        Assert(bytes.SequenceEqual(output.ToArray()) && PacketCapture.Read(output).Packets.Count == 1, "The transferred binary capture opens unchanged.");
        try
        {
            using var rejected = new MemoryStream();
            await reader.TransferFileAsync(profile with { HostPublicKey = PublicKey() }, password, protocol, remote, rejected, false, progress, timeout.Token);
            throw new Exception("A different host key was accepted.");
        }
        catch (GaiaReadException exception) when (exception.Issue is RunIssue.HostKeyRejected or RunIssue.SshNegotiationFailed) { }
        Console.WriteLine($"PASS: {protocol} upload/download, capture bytes and host trust.");
        return 0;
    }

    private static async Task<int> CheckModelLoopbackAsync(Uri endpoint)
    {
        using var key = new SecureString();
        foreach (char value in "fixture-key") key.AppendChar(value);
        Assert(await ModelReviewClient.AskAsync(endpoint, "fixture-model", key, "What failed?", "synthetic output", default) == "fixture response",
            "A model-compatible response renders as text.");
        try
        {
            await ModelReviewClient.AskAsync(new Uri(endpoint, "/redirect"), "fixture-model", key, "Question", "synthetic output", default);
            throw new Exception("Model endpoint redirect was followed.");
        }
        catch (InvalidOperationException exception) when (exception.Message.Contains("yönlendirme")) { }
        Console.WriteLine("PASS: model API request, bearer header, response and redirect rejection.");
        return 0;
    }
}
