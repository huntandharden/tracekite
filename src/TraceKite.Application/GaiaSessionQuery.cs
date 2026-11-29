namespace TraceKite.Application;

public sealed class GaiaSessionQuery
{
    private static readonly HashSet<string> Clish = new(Enum.GetValues<GaiaReadOperation>()
        .Select(GaiaReadOperations.Command).Concat([
            "show dns secondary", "show dns tertiary", "show ipv6-state", "show config-state",
            "show core-dump total", "show core-dump per_process", "show ssh server password-authentication"
        ]), StringComparer.Ordinal);

    private static readonly HashSet<string> Expert = new([
        "arp -a", "df -h", "free -k -t", "free -m", "uptime", "uname -a", "netstat -s", "netstat -rn", "netstat -ni",
        "fw stat", "fw stat -s", "fw stat -l", "fw stat -i -l", "fw getifs", "fw ctl arp", "fw ctl pstat",
        "fw ctl multik stat", "fw ctl affinity -l -a -v", "fw tab -t connections -s",
        "fw tab -t fwx_alloc -t fwx_cache -s", "fwaccel stat", "fwaccel stats", "fwaccel6 stat",
        "cphaprob state", "cphaprob stat", "cphaprob -a if", "cphaprob -i list", "cphaprob list",
        "cphaprob syncstat", "cphaprob igmp", "cphaprob fcustat", "cphaprob ldstat", "cphaprob tablestat",
        "cpstat fw", "cpstat mg", "cpstat os", "cpstat blades", "cpstat vpn -f all", "cpstat os -f all",
        "cpstat antimalware -f update_status", "cpstat threat-emulation -f file_type_stat_file_scanned",
        "cpwd_admin list", "mdsstat", "vsx stat", "vsx stat -v", "vpn ver", "vpn accel stat -l",
        "pdp status", "pdp connections", "pep show status", "cpmq get", "fwm ver", "cpinfo -v"
    ], StringComparer.Ordinal);

    private static readonly HashSet<string> ExpertCommandFamilies = new([
        "fw", "fwaccel", "fwaccel6", "vpn", "vpn6", "cphaprob", "cphaconf", "clusterXL_admin",
        "cpstat", "cpview", "cpinfo", "cpwd_admin", "cpd_admin", "cp_log_export", "cpca_client",
        "cp_conf", "cplic", "cpmq", "fwm", "mdsstat", "mdsstart", "mdsstop", "mdsquerydb",
        "mgmt_cli", "migrate_server", "pdp", "pep", "adlog", "ips", "tecli", "vsx",
        "arp", "cat", "cd", "df", "ethtool", "free", "grep", "ip", "netstat", "ps", "sar", "tail", "tcpdump", "uname", "uptime"
    ], StringComparer.Ordinal);

    private static readonly HashSet<string> PerformanceClish = new([
        "show version os edition", "show dynamic-balancing state"
    ], StringComparer.Ordinal);

    private static readonly HashSet<string> PerformanceExpert = new([
        "fw ver", "fwaccel stats -p", "fwaccel stats -s", "fwaccel templates -s",
        "fwaccel dos config get", "mq_mng --show -a"
    ], StringComparer.Ordinal);

    internal static GaiaSessionQuery? FromPerformance(string command, GaiaShellMode mode) =>
        (mode == GaiaShellMode.Clish ? PerformanceClish : PerformanceExpert).Contains(command) ? new(command, mode) : null;

    private GaiaSessionQuery(string command, GaiaShellMode mode)
    {
        Command = command;
        Mode = mode;
    }

    public string Command { get; }
    public GaiaShellMode Mode { get; }

    public static GaiaSessionQuery FromOperation(GaiaReadOperation operation) =>
        new(GaiaReadOperations.Command(operation), GaiaShellMode.Clish);

    public static GaiaSessionQuery? FromWorkbook(string command, GaiaShellMode? mode)
    {
        string candidate = command.Replace('–', '-').Trim();
        if (mode != GaiaShellMode.Expert && Clish.Contains(candidate))
            return new GaiaSessionQuery(candidate, GaiaShellMode.Clish);
        if (mode != GaiaShellMode.Clish && Expert.Contains(candidate))
            return new GaiaSessionQuery(candidate, GaiaShellMode.Expert);
        return null;
    }

    internal static GaiaShellMode? ReferenceMode(string command)
    {
        command = command.Trim();
        if (command is "show syslog all" || Clish.Contains(command))
            return GaiaShellMode.Clish;
        int end = command.IndexOfAny([' ', '\t', '\r', '\n']);
        string executable = end < 0 ? command : command[..end];
        return ExpertCommandFamilies.Contains(executable) ? GaiaShellMode.Expert : null;
    }
}
