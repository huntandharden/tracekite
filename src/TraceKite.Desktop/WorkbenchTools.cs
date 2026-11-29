using System.IO;
using System.Net.Http;
using System.Windows;
using Microsoft.Win32;
using TraceKite.Application;
using TraceKite.Domain;
using TraceKite.Infrastructure;

namespace TraceKite.Desktop;

internal sealed class WorkbenchTools(Window owner, WorkspaceViewModel workspace, string directory, UiPreferences preferences,
    Action<string, object> send)
{
    private CancellationTokenSource? fileWork;
    private CancellationTokenSource? modelWork;
    private bool usesDevice;
    private PacketCapture? capture;
    private string captureName = "";
    internal bool IsBusy => fileWork is not null || modelWork is not null;

    internal async Task FileAsync(WorkbenchRequest request)
    {
        if (fileWork is not null || request.Op != "capture.local" && !workspace.CanTransferFiles) return;
        using var operation = new CancellationTokenSource();
        fileWork = operation;
        usesDevice = request.Op != "capture.local";
        var token = operation.Token;
        send("fileState", new { busy = true, text = "Dosya işlemi başlatıldı." });
        string status = "Dosya seçilmedi.";
        try
        {
            if (request.Op == "capture.local")
            {
                var local = new OpenFileDialog
                {
                    Title = preferences.Pick("Paket kaydı aç", "Open a packet capture"),
                    Filter = preferences.Pick("Paket dosyaları|*.pcap;*.pcapng;*.cap|Tüm dosyalar|*.*",
                        "Packet captures|*.pcap;*.pcapng;*.cap|All files|*.*")
                };
                if (local.ShowDialog(owner) != true) return;
                var parsed = await Task.Run(() =>
                {
                    using var input = File.OpenRead(local.FileName);
                    return PacketCapture.Read(input, token);
                }, token);
                OpenCapture(parsed, Path.GetFileName(local.FileName));
                status = "Yerel PCAP açıldı.";
                return;
            }

            string remote = SshGaiaVersionReader.ValidateRemoteFile(request.Text("path", 4096).Trim());
            var protocol = request.Text("protocol", 4) switch
            {
                "SCP" => GaiaTransferProtocol.Scp, "SFTP" => GaiaTransferProtocol.Sftp,
                _ => throw new ArgumentException("Dosya aktarım protokolünü seçin.")
            };
            string? user = request.Text("user", 64).Trim();
            if (user.Length == 0) user = null;
            var auth = request.Text("auth", 12) == "PublicKey" ? SshAuthentication.PublicKey : SshAuthentication.Password;
            using var secret = request.Secret("secret", 1024);
            var progress = new TransferProgress(new Progress<long>(value =>
            {
                if (ReferenceEquals(fileWork, operation))
                    send("fileState", new { busy = true, text = $"{value / 1024d:N1} KiB aktarıldı." });
            }));
            Task Transfer(Stream stream, bool upload) =>
                workspace.TransferFileAsync(protocol, remote, stream, upload, user, auth, secret, progress, token);

            if (request.Op == "file.upload")
            {
                var dialog = new OpenFileDialog
                {
                    Title = preferences.Pick("Cihaza gönderilecek dosya", "Choose a file to upload"),
                    Filter = preferences.Pick("Tüm dosyalar|*.*", "All files|*.*")
                };
                if (dialog.ShowDialog(owner) != true) return;
                if (protocol == GaiaTransferProtocol.Scp &&
                    MessageBox.Show(owner, $"{workspace.TransferDevice}\n{remote}\n\n" +
                        preferences.Pick("SCP bu yoldaki bir dosyanın üzerine yazabilir. Kesinti durumunda kısmi dosya kalabilir.",
                            "SCP may overwrite a file at this path. An interruption can leave a partial file."),
                        preferences.Pick("TraceKite · Cihaza yükle", "TraceKite · Upload to device"),
                        MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK)
                { status = "Yükleme iptal edildi."; return; }
                await using var input = File.OpenRead(dialog.FileName);
                await Transfer(input, true);
                status = "Dosya cihaza yüklendi.";
            }
            else if (request.Op == "file.download")
            {
                string name = remote[(remote.LastIndexOf('/') + 1)..];
                var dialog = new SaveFileDialog { Title = preferences.Pick("İndirilen dosyayı kaydet", "Save the downloaded file"),
                    Filter = preferences.Pick("Tüm dosyalar|*.*", "All files|*.*"),
                    FileName = new string(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()),
                    AddExtension = false, OverwritePrompt = true };
                if (dialog.ShowDialog(owner) != true) return;
                await LocalFileDownload.WriteAsync(dialog.FileName, stream => Transfer(stream, false), token);
                status = "Dosya kaydedildi.";
            }
            else
            {
                Directory.CreateDirectory(directory);
                await using var snapshot = new FileStream(Path.Combine(directory, $".capture-{Guid.NewGuid():N}.part"), FileMode.CreateNew,
                    FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
                using var bounded = new CaptureDownloadStream(snapshot);
                await Transfer(bounded, false);
                var parsed = await Task.Run(() => PacketCapture.Read(snapshot, token), token);
                OpenCapture(parsed, $"{workspace.TransferDevice} · {remote}");
                status = "Cihazdaki PCAP açıldı.";
            }
        }
        catch (GaiaReadException exception) { status = RunRow.IssueDetail(exception.Issue); }
        catch (OperationCanceledException) { status = "Dosya işlemi iptal edildi."; }
        catch (EndOfStreamException) { status = "Paket dosyası eksik veya kesilmiş."; }
        catch (UnauthorizedAccessException) { status = "Dosyaya erişim izni yok."; }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException) { status = exception.Message; }
        finally
        {
            usesDevice = false;
            fileWork = null;
            send("fileState", new { busy = false, text = status });
            workspace.ShowStatus(status);
        }
    }

    internal void CancelDeviceTransfer() { if (usesDevice) CancelTransfer(); }
    internal void CancelTransfer() => fileWork?.Cancel();
    internal void CancelModel() => modelWork?.Cancel();
    internal void CancelAll() { CancelTransfer(); CancelModel(); }

    private void OpenCapture(PacketCapture data, string name)
    {
        capture = data;
        captureName = name;
        SendPackets("", 0);
    }

    internal void FindPackets(WorkbenchRequest request) => SendPackets(request.Text("filter", 250), request.Integer("page"));

    private void SendPackets(string filter, int page)
    {
        if (capture is not { } data) return;
        const int pageSize = 100;
        var terms = filter.Split(' ', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var matching = terms.Length == 0 ? data.Packets : data.Packets.Where(packet => terms.All(term =>
            packet.Protocol.Contains(term, StringComparison.OrdinalIgnoreCase) || packet.Source.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            packet.Destination.Contains(term, StringComparison.OrdinalIgnoreCase) || packet.Info.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            int.TryParse(term, out int number) && packet.Number == number)).ToArray();
        int pages = Math.Max(1, (matching.Count + pageSize - 1) / pageSize);
        page = Math.Clamp(page, 0, pages - 1);
        send("capture", new
        {
            name = captureName, data.Format, data.HasMore, filter, page, pages, count = matching.Count,
            packets = matching.Skip(page * pageSize).Take(pageSize).Select(x => new { x.Number, x.Time, x.Source, x.Destination, x.Protocol, x.Info, x.OriginalLength })
        });
    }

    internal void ReadPacket(WorkbenchRequest request)
    {
        int index = request.Integer("number") - 1;
        if (capture is { } data && index >= 0 && index < data.Packets.Count)
            send("packet", data.Packets[index].Describe());
    }

    internal async Task AskAsync(WorkbenchRequest request)
    {
        if (modelWork is not null) return;
        using var operation = new CancellationTokenSource();
        modelWork = operation;
        string answer = "", status = "";
        send("model", new { busy = true, text = "Model yanıtı bekleniyor.", answer });
        try
        {
            Uri endpoint = ModelReviewClient.ValidateEndpoint(request.Text("endpoint", 2048));
            string model = request.Text("model", 200).Trim();
            string question = request.Text("question", ModelReviewClient.MaxQuestionLength).Trim();
            string context = request.Text("context", ModelReviewClient.MaxContextLength);
            using var key = request.Secret("key", 2048);
            answer = TroubleshootingCatalog.CleanOutput(await ModelReviewClient.AskAsync(endpoint, model, key, question, context, operation.Token));
            status = $"{model} · {endpoint.Authority}";
        }
        catch (OperationCanceledException) { status = "Model isteği iptal edildi."; }
        catch (HttpRequestException) { status = "Model sunucusuna ulaşılamadı. Adresi, ağ erişimini ve sertifikayı kontrol edin."; }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or InvalidOperationException or TimeoutException)
        { status = exception.Message; }
        catch (IOException) { status = "Model yanıtı okunamadı."; }
        finally
        {
            modelWork = null;
            send("model", new { busy = false, text = status, answer });
        }
    }
}

internal static class LocalFileDownload
{
    internal static async Task WriteAsync(string target, Func<Stream, Task> copy, CancellationToken token)
    {
        bool overwrite = File.Exists(target);
        string temporary = Path.Combine(Path.GetDirectoryName(target)!, $".tracekite-{Guid.NewGuid():N}.part");
        bool created = false;
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
            {
                created = true;
                await copy(output);
                await output.FlushAsync(token);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, target, overwrite);
            created = false;
        }
        finally { if (created) File.Delete(temporary); }
    }
}

internal sealed class TransferProgress(IProgress<long> output) : IProgress<long>
{
    private long lastTick = -1;
    public void Report(long value)
    {
        long now = Environment.TickCount64;
        if (lastTick >= 0 && now - lastTick < 160) return;
        lastTick = now;
        output.Report(value);
    }
}

internal sealed class CaptureDownloadStream(FileStream file) : Stream
{
    public override bool CanWrite => true;
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override long Length => file.Length;
    public override long Position { get => file.Position; set => throw new NotSupportedException(); }
    public override void Flush() => file.Flush();
    public override Task FlushAsync(CancellationToken cancellationToken) => file.FlushAsync(cancellationToken);
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count)
    {
        EnsureSpace(count);
        file.Write(buffer, offset, count);
    }
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        EnsureSpace(buffer.Length);
        return file.WriteAsync(buffer, cancellationToken);
    }
    private void EnsureSpace(int count)
    {
        if (file.Position + count > PacketCapture.MaxFileSize)
            throw new InvalidDataException("Paket inceleyici en fazla 128 MiB açabilir. Büyük dosyayı ayrı olarak indirebilirsin.");
    }
}
