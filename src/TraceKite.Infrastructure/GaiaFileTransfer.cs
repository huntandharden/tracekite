using System.Security;
using Renci.SshNet;
using Renci.SshNet.Common;
using TraceKite.Application;
using TraceKite.Domain;

namespace TraceKite.Infrastructure;

public sealed partial class SshGaiaVersionReader : IGaiaFileTransfer
{
    public static string ValidateRemoteFile(string path)
    {
        if (path.Length is < 2 or > 4096 || path[0] != '/' || path.Split('/').Skip(1).Any(
            part => part.Length == 0 || part is "." or ".." || part.Any(char.IsControl)))
            throw new ArgumentException("Cihazda dosyanın tam yolunu yazın. Örnek: /var/log/tani.tar.gz");
        return path;
    }

    public Task TransferFileAsync(DeviceProfile profile, SecureString credential, GaiaTransferProtocol protocol,
        string remote, Stream local, bool upload, IProgress<long> progress, CancellationToken token) =>
        Task.Run(async () =>
        {
            ValidateRemoteFile(remote);
            try
            {
                if (protocol == GaiaTransferProtocol.Sftp)
                {
                    using var client = await ConnectTransferAsync(profile, credential,
                        static connection => new SftpClient(connection) { OperationTimeout = TimeSpan.FromSeconds(25) }, token);
                    if (upload)
                        await UploadSftpAsync(client, remote, local, progress, token);
                    else
                        await client.DownloadFileAsync(remote, local,
                            new TransferProgress<DownloadFileProgressReport>(progress, report => checked((long)report.TotalBytesDownloaded)), token);
                    return;
                }

                if (protocol != GaiaTransferProtocol.Scp) throw new ArgumentOutOfRangeException(nameof(protocol));
                using var scp = await ConnectTransferAsync(profile, credential, static connection =>
                    new ScpClient(connection, RemotePathTransformation.ShellQuote) { OperationTimeout = TimeSpan.FromSeconds(25) }, token);
                using var interrupt = token.UnsafeRegister(static state => ((ScpClient)state!).Dispose(), scp);
                token.ThrowIfCancellationRequested();
                scp.Downloading += (_, args) => progress.Report(args.Downloaded);
                scp.Uploading += (_, args) => progress.Report(args.Uploaded);
                if (upload) scp.Upload(local, remote);
                else scp.Download(remote, local);
                token.ThrowIfCancellationRequested();
            }
            catch (Exception exception) when (token.IsCancellationRequested && exception is SshException or IOException or ObjectDisposedException)
            {
                token.ThrowIfCancellationRequested();
                throw;
            }
            catch (SftpPermissionDeniedException)
            {
                throw new IOException("SSH hesabının bu dosya veya klasör için gerekli izni yok.");
            }
            catch (SftpPathNotFoundException)
            {
                throw new IOException("Cihazdaki dosya veya üst klasör bulunamadı.");
            }
            catch (SshOperationTimeoutException)
            {
                throw new IOException("Dosya aktarımı zaman aşımına uğradı.");
            }
            catch (SshException exception)
            {
                throw new IOException("Dosya aktarımı reddedildi. Protokolü, cihazdaki dosya yolunu ve SSH hesabının erişim iznini kontrol edin.", exception);
            }
        }, token);

    private static Task<T> ConnectTransferAsync<T>(DeviceProfile profile, SecureString credential,
        Func<ConnectionInfo, T> factory, CancellationToken token) where T : BaseClient
    {
        profile = profile.Validate();
        if (profile.HostPublicKey.Length == 0)
            throw new GaiaReadException(RunIssue.TrustRequired);
        if (profile.Authentication == SshAuthentication.PublicKey)
        {
            string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
            return AuthenticateKeyAsync(profile, credential, directory, factory, token);
        }
        if (credential.Length == 0)
            throw new GaiaReadException(RunIssue.PasswordRequired);
        return AuthenticatePasswordAsync(profile, credential, factory, token);
    }

    private static async Task UploadSftpAsync(SftpClient client, string remote, Stream local, IProgress<long> progress,
        CancellationToken token)
    {
        if (await client.ExistsAsync(remote, token))
            throw new IOException("Bu cihaz yolunda bir dosya zaten var. Yeni bir dosya adı girin.");
        string staging = remote[..(remote.LastIndexOf('/') + 1)] + ".tracekite-" + Guid.NewGuid().ToString("N") + ".part";
        bool staged = false;
        try
        {
            await using (var output = await client.OpenAsync(staging, FileMode.CreateNew, FileAccess.Write, token))
            {
                staged = true;
                var buffer = new byte[64 * 1024];
                int read;
                long total = 0;
                while ((read = await local.ReadAsync(buffer.AsMemory(), token)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), token);
                    progress.Report(total += read);
                }
                await output.FlushAsync(token);
            }
            token.ThrowIfCancellationRequested();
            await client.RenameFileAsync(staging, remote, CancellationToken.None);
            staged = false;
        }
        finally
        {
            if (staged && client.IsConnected)
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try { await client.DeleteFileAsync(staging, cleanup.Token); }
                catch (Exception exception) when (exception is SshException or IOException or OperationCanceledException) { }
            }
        }
    }

    private sealed class TransferProgress<T>(IProgress<long> progress, Func<T, long> bytes) : IProgress<T>
    {
        public void Report(T value) => progress.Report(bytes(value));
    }
}
