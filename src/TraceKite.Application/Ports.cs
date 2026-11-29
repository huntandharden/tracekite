using System.Security;
using TraceKite.Domain;

namespace TraceKite.Application;

public interface IWorkspaceStore
{
    Task<IReadOnlyList<DeviceProfile>> LoadProfilesAsync(CancellationToken cancellationToken = default);
    Task SaveProfileAsync(DeviceProfile profile, DeviceProfile? expected, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<VersionRun>> LoadRunsAsync(CancellationToken cancellationToken = default);
    Task RecordRunAsync(VersionRun run, CancellationToken cancellationToken = default);
}

public sealed record SshHostIdentity(string Host, int Port, string PublicKey, string Fingerprint);

public delegate Task<bool> ConfirmSshHost(SshHostIdentity identity, CancellationToken cancellationToken);

public enum GaiaShellMode
{
    Clish,
    Expert
}

public enum GaiaTransferProtocol { Scp, Sftp }

public interface IGaiaFileTransfer
{
    Task TransferFileAsync(DeviceProfile profile, SecureString credential, GaiaTransferProtocol protocol, string remote,
        Stream local, bool upload, IProgress<long> progress, CancellationToken cancellationToken);
}

public enum TerminalCommandEnd
{
    PromptReturned,
    Interrupted,
    SessionClosed
}

public sealed record TerminalCommandResult(string Output, TerminalCommandEnd End);

public interface IGaiaInteractiveSession : IDisposable
{
    bool IsOpen { get; }
    GaiaShellMode Mode { get; }
    string InitialOutput { get; }
    bool TerminalReady { get; }
    bool ExpertPasswordPending { get; }
    event EventHandler? Closed;
    event EventHandler<string>? TerminalOutput;
    event EventHandler? TerminalStateChanged;
    Task SendTerminalInputAsync(string input);
    Task<TerminalCommandResult> RunTransferredCommandAsync(string command);
    Task ResizeTerminalAsync(int columns, int rows);
    Task<string> RunAsync(GaiaSessionQuery query, CancellationToken cancellationToken);
    Task ChangeModeAsync(GaiaShellMode mode, CancellationToken cancellationToken);
}

public interface IGaiaCommandReader
{
    Task<string> ReadAsync(DeviceProfile profile, CancellationToken cancellationToken, SecureString? password = null,
        ConfirmSshHost? confirmHost = null, GaiaReadOperation operation = GaiaReadOperation.Version);

    Task VerifyPasswordAsync(DeviceProfile profile, CancellationToken cancellationToken, SecureString? password,
        ConfirmSshHost? confirmHost = null);

    Task<IGaiaInteractiveSession> OpenPasswordSessionAsync(DeviceProfile profile, CancellationToken cancellationToken,
        SecureString? password, ConfirmSshHost? confirmHost = null);
    Task<IGaiaInteractiveSession> OpenKeySessionAsync(DeviceProfile profile, SecureString? passphrase, CancellationToken cancellationToken);
}

public sealed class GaiaReadException(RunIssue issue) : Exception(issue.ToString())
{
    public RunIssue Issue { get; } = issue;
}

public sealed class ProfileConflictException() : InvalidOperationException("Profil başka bir oturumda değiştirildi.");
