using System.Security;
using TraceKite.Domain;

namespace TraceKite.Application;

public sealed class ReadGaiaVersion(IGaiaCommandReader reader, IWorkspaceStore store)
{
    private const string SampleOutput = """
        Product version Check Point Gaia R82.20
        OS build 123
        OS kernel version 4.18.0-0.sample
        OS edition 64-bit
        """;

    public async Task<VersionRun> RunAsync(
        DeviceProfile? profile, EvidenceSource source, CancellationToken cancellationToken = default, SecureString? password = null,
        ConfirmSshHost? confirmHost = null, IGaiaInteractiveSession? session = null)
    {
        if (source is not (EvidenceSource.Sample or EvidenceSource.SshClish))
            throw new ArgumentOutOfRangeException(nameof(source));

        var started = DateTimeOffset.UtcNow;
        GaiaVersion? version = null;
        var status = RunStatus.Failed;
        var issue = RunIssue.None;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            string output = source == EvidenceSource.Sample
                ? SampleOutput
                : session is null
                    ? await ReadSshAsync(profile, cancellationToken, password, confirmHost)
                    : await session.RunAsync(GaiaSessionQuery.FromOperation(GaiaReadOperation.Version), cancellationToken);
            version = GaiaVersionParser.Parse(output);
            status = version.Status;
        }
        catch (GaiaReadException exception)
        {
            issue = exception.Issue;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            status = RunStatus.Cancelled;
        }

        var run = new VersionRun(Guid.NewGuid(), source == EvidenceSource.SshClish ? profile?.Id : null,
            started, DateTimeOffset.UtcNow, source, status, issue, version);
        await store.RecordRunAsync(run);
        return run;
    }

    private Task<string> ReadSshAsync(DeviceProfile? profile, CancellationToken cancellationToken, SecureString? password,
        ConfirmSshHost? confirmHost)
    {
        profile = profile?.Validate() ?? throw new GaiaReadException(RunIssue.TrustRequired);
        if (profile.Authentication != SshAuthentication.Password)
            return reader.ReadAsync(profile, cancellationToken);
        if (profile.HostPublicKey.Length == 0 && confirmHost is null)
            throw new GaiaReadException(RunIssue.TrustRequired);
        if (password is not { Length: > 0 })
            throw new GaiaReadException(RunIssue.PasswordRequired);
        return reader.ReadAsync(profile, cancellationToken, password, confirmHost);
    }
}
