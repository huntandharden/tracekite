using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Win32;
using TraceKite.Application;
using TraceKite.Domain;
using TraceKite.Infrastructure;

namespace TraceKite.Desktop;

public partial class MainWindow
{
    private CancellationTokenSource? fileWork;
    private bool fileWorkUsesDevice;
    private string[] captureFilter = [];

    private GaiaTransferProtocol TransferProtocol => TransferProtocolInput.SelectedIndex == 0 ? GaiaTransferProtocol.Scp : GaiaTransferProtocol.Sftp;

    private void OnOpenFileWorkspace(object sender, RoutedEventArgs e)
    {
        FilesTab.IsSelected = true;
        RemoteFileInput.Focus();
    }

    private void OnRemotePathChanged(object sender, TextChangedEventArgs e) => UpdateFileActions();

    private void UpdateFileActions()
    {
        if (OpenLocalCaptureButton is null) return;
        bool free = fileWork is null;
        bool connected = viewModel.CanTransferFiles;
        bool hasPath = !string.IsNullOrWhiteSpace(RemoteFileInput.Text);
        UploadFileButton.IsEnabled = DownloadFileButton.IsEnabled = OpenRemoteCaptureButton.IsEnabled = free && connected && hasPath;
        RemoteFileInput.IsEnabled = TransferProtocolInput.IsEnabled = free;
        OpenLocalCaptureButton.IsEnabled = free;
        TransferAccountPanel.IsEnabled = connected && free;
        CancelFileWorkButton.Visibility = free ? Visibility.Collapsed : Visibility.Visible;
        if (free && !connected) FileWorkStatus.Text = "Dosya aktarmak için cihaza bağlan.";
        else if (free && connected && !hasPath) FileWorkStatus.Text = "Cihazda dosyanın tam yolunu yaz.";
        else if (free && FileWorkStatus.Text is "Dosya aktarmak için cihaza bağlan." or "Cihazda dosyanın tam yolunu yaz.")
            FileWorkStatus.Text = "";
    }

    private bool TryGetRemoteFile(out string remote)
    {
        remote = RemoteFileInput.Text.Trim();
        if (fileWork is not null || !viewModel.CanTransferFiles) return false;
        try
        {
            SshGaiaVersionReader.ValidateRemoteFile(remote);
            return true;
        }
        catch (ArgumentException exception)
        {
            FileWorkStatus.Text = exception.Message;
            return false;
        }
    }

    private async void OnUploadFile(object sender, RoutedEventArgs e)
    {
        if (!TryGetRemoteFile(out string remote)) return;
        var protocol = TransferProtocol;
        var dialog = new OpenFileDialog { Title = "Cihaza yüklenecek dosyayı seç", Filter = "Tüm dosyalar|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        if (protocol == GaiaTransferProtocol.Scp && MessageBox.Show(this,
            $"{viewModel.TransferDevice}\n{remote}\n\nSCP, bu yoldaki mevcut dosyanın üzerine yazabilir. Yükleme kesilirse kısmi dosya kalabilir.",
            "SCP ile yükle", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK)
            return;

        await RunFileWorkAsync("Dosya yükleniyor", remote, async (progress, token) =>
        {
            await using var input = File.OpenRead(dialog.FileName);
            await TransferFileAsync(protocol, remote, input, upload: true, progress, token);
            return "Dosya cihaza yüklendi.";
        });
    }

    private async void OnDownloadFile(object sender, RoutedEventArgs e)
    {
        if (!TryGetRemoteFile(out string remote)) return;
        var protocol = TransferProtocol;
        string remoteName = remote[(remote.LastIndexOf('/') + 1)..];
        string suggestedName = new(remoteName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray());
        var dialog = new SaveFileDialog { Title = "İndirilen dosyanın kaydedileceği yeri seç", Filter = "Tüm dosyalar|*.*",
            FileName = suggestedName, OverwritePrompt = true, AddExtension = false };
        if (dialog.ShowDialog(this) != true) return;
        await RunFileWorkAsync("Dosya indiriliyor", remote, async (progress, token) =>
        {
            await LocalFileDownload.WriteAsync(dialog.FileName,
                output => TransferFileAsync(protocol, remote, output, upload: false, progress, token), token);
            return "Dosya kaydedildi.";
        });
    }

    private async void OnOpenRemoteCapture(object sender, RoutedEventArgs e)
    {
        if (!TryGetRemoteFile(out string remote)) return;
        var protocol = TransferProtocol;
        string name = $"{viewModel.TransferDevice} · {remote}";
        await RunFileWorkAsync("PCAP indiriliyor", remote, async (progress, token) =>
        {
            Directory.CreateDirectory(App.WorkspaceDirectory);
            string temporary = Path.Combine(App.WorkspaceDirectory, ".capture-" + Guid.NewGuid().ToString("N") + ".part");
            await using var snapshot = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536,
                FileOptions.Asynchronous | FileOptions.DeleteOnClose);
            using var bounded = new CaptureDownloadStream(snapshot);
            await TransferFileAsync(protocol, remote, bounded, upload: false, progress, token);
            var capture = await Task.Run(() => PacketCapture.Read(snapshot, token), token);
            ShowCapture(capture, name);
            return "Cihazdaki paket kaydı açıldı.";
        });
    }

    private async void OnOpenLocalCapture(object sender, RoutedEventArgs e)
    {
        if (fileWork is not null) return;
        var dialog = new OpenFileDialog { Title = "Paket kayıt dosyasını seç", Filter = "Paket kayıtları|*.pcap;*.pcapng;*.cap|Tüm dosyalar|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        await RunFileWorkAsync("Paketler okunuyor", null, async (_, token) =>
        {
            var capture = await Task.Run(() =>
            {
                using var input = File.OpenRead(dialog.FileName);
                return PacketCapture.Read(input, token);
            }, token);
            ShowCapture(capture, Path.GetFileName(dialog.FileName));
            return "Yerel paket kaydı açıldı.";
        });
    }

    private async Task RunFileWorkAsync(string title, string? remote, Func<IProgress<long>, CancellationToken, Task<string>> work)
    {
        if (fileWork is not null) return;
        using var cancellation = new CancellationTokenSource();
        fileWork = cancellation;
        fileWorkUsesDevice = remote is not null;
        UpdateFileActions();
        FileWorkStatus.Text = title + "…";
        var progress = new TransferProgress(new Progress<long>(bytes =>
        {
            if (ReferenceEquals(fileWork, cancellation)) FileWorkStatus.Text = $"{title} · {bytes / 1024d:N1} KiB";
        }));
        string status;
        try { status = await work(progress, cancellation.Token); }
        catch (OperationCanceledException) { status = "Dosya işlemi iptal edildi."; }
        catch (GaiaReadException exception) { status = RunRow.IssueDetail(exception.Issue); }
        catch (EndOfStreamException) { status = "Paket dosyası eksik veya kesilmiş."; }
        catch (Exception exception) when (exception is InvalidDataException or ArgumentException) { status = exception.Message; }
        catch (UnauthorizedAccessException) { status = "Dosyaya erişim izni yok."; }
        catch (IOException exception) { status = exception.Message; }
        finally
        {
            fileWork = null;
            fileWorkUsesDevice = false;
            UpdateFileActions();
            CompletePendingClose();
        }
        FileWorkStatus.Text = status;
        FileWorkStatus.ToolTip = remote is null ? status : $"{remote}\n{status}";
        viewModel.ShowStatus(status);
    }

    private void OnCancelFileWork(object sender, RoutedEventArgs e) => fileWork?.Cancel();

    private async Task TransferFileAsync(GaiaTransferProtocol protocol, string remote, Stream local, bool upload,
        IProgress<long> progress, CancellationToken token)
    {
        string? user = TransferAccountPanel.IsExpanded ? TransferUserInput.Text.Trim() : null;
        var authentication = TransferAuthInput.SelectedIndex == 0 ? SshAuthentication.Password : SshAuthentication.PublicKey;
        using var secret = TransferKeyInput.SecurePassword;
        await viewModel.TransferFileAsync(protocol, remote, local, upload, user, authentication, secret, progress, token);
    }

    private void ResetTransferAccount()
    {
        TransferKeyInput.Clear();
        TransferUserInput.Clear();
        TransferAuthInput.SelectedIndex = 0;
        TransferAccountPanel.IsExpanded = false;
    }

    internal void ShowCapture(PacketCapture capture, string name)
    {
        CaptureFilterInput.Clear();
        CaptureGrid.ItemsSource = capture.Packets;
        CaptureStatus.Text = $"{name}  ·  {capture.Format}" + (capture.HasMore ? "  ·  İlk 50.000 paket" : "");
        CaptureStatus.ToolTip = CaptureStatus.Text;
        CaptureGrid.SelectedIndex = capture.Packets.Count > 0 ? 0 : -1;
        UpdateCaptureFilter();
    }

    private void OnCaptureFilterChanged(object sender, TextChangedEventArgs e) => UpdateCaptureFilter();

    private void UpdateCaptureFilter()
    {
        if (CaptureGrid?.ItemsSource is not { } source) return;
        captureFilter = CaptureFilterInput.Text.Split(' ', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var view = CollectionViewSource.GetDefaultView(source);
        view.Filter = captureFilter.Length == 0 ? null : item => item is CapturedPacket packet && captureFilter.All(term =>
            packet.Protocol.Contains(term, StringComparison.OrdinalIgnoreCase) || packet.Source.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            packet.Destination.Contains(term, StringComparison.OrdinalIgnoreCase) || packet.Info.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            int.TryParse(term, out int number) && number == packet.Number);
        CaptureMatchCount.Text = $"{CaptureGrid.Items.Count:N0} paket";
    }

    private void OnCapturePacketChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CapturePacketDetails is not null)
            CapturePacketDetails.Text = (CaptureGrid.SelectedItem as CapturedPacket)?.Describe() ?? "";
    }

}
