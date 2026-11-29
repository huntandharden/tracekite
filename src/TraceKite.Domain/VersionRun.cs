namespace TraceKite.Domain;

public enum EvidenceSource
{
    Sample,
    SshClish
}

public enum RunStatus
{
    Complete,
    Partial,
    Unrecognized,
    Failed,
    Cancelled
}

public enum RunIssue
{
    None,
    TrustRequired,
    HostKeyRejected,
    AuthenticationFailed,
    ConnectionFailed,
    CommandRejected,
    OpenSshUnavailable,
    TimedOut,
    OutputLimit,
    PasswordRequired,
    HostKeyNotConfirmed,
    PasswordMethodUnavailable,
    AdditionalAuthenticationRequired,
    SshNegotiationFailed,
    SessionClosed,
    ShellPromptUnavailable,
    ExpertPasswordRequired,
    ExpertAuthenticationFailed,
    TerminalBusy,
    LocalPrivateKeyUnavailable,
    ExpertAccessUnavailable,
    ExpertPromptUnavailable
}

public sealed record GaiaVersion(string? Release, string? Build, string? Kernel, string? Edition)
{
    public RunStatus Status => Release is null
        ? RunStatus.Unrecognized
        : Build is null || Kernel is null || Edition is null ? RunStatus.Partial : RunStatus.Complete;
}

public sealed record VersionRun(
    Guid RunId,
    Guid? ProfileId,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset FinishedAtUtc,
    EvidenceSource Source,
    RunStatus Status,
    RunIssue Issue,
    GaiaVersion? Version)
{
    public const string OperationId = "gaia.system.version";
}
