using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using TraceKite.Application;
using TraceKite.Desktop;
using TraceKite.Domain;
using TraceKite.Infrastructure;

namespace TraceKite.Checks;

internal static partial class Program
{
    private const string Fixture = """
        [Expert@lab:0]# show version all
        Product version Check Point Gaia R82.20
        OS build 987
        OS kernel version 4.18.0-372.9.1cpx86_64
        OS edition 64-bit
        """;
    private const string ClusterFixture = """
        Cluster Mode: High Availability
        ID   State     Name
        1    ACTIVE    lab-member-1
        2    STANDBY   lab-member-2
        """;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--fixture-process", var mode])
            return SimulateProcess(mode);
        if (args is ["--password-loopback", var port, var key, var outcome])
            return CheckPasswordLoopbackAsync(int.Parse(port), key, outcome).GetAwaiter().GetResult();
        if (args is ["--shell-loopback", var shellPort, var shellKey, var shellOutcome])
            return CheckShellLoopbackAsync(int.Parse(shellPort), shellKey, shellOutcome).GetAwaiter().GetResult();
        if (args is ["--shell-loopback", var keyPort, var hostKey, "manual-key", var keyFolder])
            return CheckShellLoopbackAsync(int.Parse(keyPort), hostKey, "manual-key", keyFolder).GetAwaiter().GetResult();
        if (args is ["--transfer-loopback", var filePort, var transferKey, var protocol])
            return CheckTransferLoopbackAsync(int.Parse(filePort), transferKey, Enum.Parse<GaiaTransferProtocol>(protocol)).GetAwaiter().GetResult();
        if (args is ["--model-loopback", var endpoint])
            return CheckModelLoopbackAsync(new Uri(endpoint)).GetAwaiter().GetResult();
        if (args is ["--terminal-ui", var uiOutput])
        {
            CheckTerminalUi(Path.GetFullPath(uiOutput));
            return 0;
        }
        if (args is ["--terminal-ui-fallback", var fallbackOutput])
        {
            CheckTerminalUi(Path.GetFullPath(fallbackOutput), useFallback: true);
            return 0;
        }
        if (args is ["--workbench-ui", var workbenchOutput])
        {
            CheckWorkbenchUi(Path.GetFullPath(workbenchOutput));
            return 0;
        }
        if (args is ["--portable-update", var updateOutput, var package, var guidePack])
        {
            CheckPortableUpdate(Path.GetFullPath(updateOutput), Path.GetFullPath(package), Path.GetFullPath(guidePack));
            return 0;
        }

        try
        {
            CheckParsing();
            CheckProfiles();
            CheckCatalog();
            CheckTriageCoverage();
            CheckPacketCaptures();
            var testRoot = Path.GetFullPath(args.Length == 0 ? ".test-artifacts" : args[0]);
            Directory.CreateDirectory(testRoot);
            var testId = Guid.NewGuid().ToString("N");
            CheckStorageAndRunsAsync(Path.Combine(testRoot, testId)).GetAwaiter().GetResult();
            CheckOpenSshAsync(testRoot).GetAwaiter().GetResult();
            CheckDesktop(Path.Combine(testRoot, testId, "desktop"), Path.Combine(testRoot, "workspace.png"));
            Console.WriteLine("PASS: parser, profile storage/concurrency, SSH key/password routing and trust, process limits, WPF form and result.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static void CheckTriageCoverage()
    {
        var flows = TriageWorkflow.All;
        var registry = TroubleshootingCatalog.Entries.ToDictionary(entry => entry.Id);
        var cases = flows.Where(flow => flow.References is { Length: > 0 }).ToArray();
        Assert(flows.Count >= 52 && cases.Length >= 41, "Specific symptoms extend the original guided workflows.");
        Assert(cases.SelectMany(flow => flow.References!).Select(id => registry[id].Performance?.Chapter)
            .OfType<int>().Distinct().Order().SequenceEqual(Enumerable.Range(1, 10)), "Guided scenarios reference all ten performance chapters.");
        foreach (var flow in cases)
        {
            var steps = flow.Steps.ToDictionary(step => step.Id);
            var visited = new HashSet<string>();
            var visiting = new HashSet<string>();
            Visit(flow.Steps[0].Id);
            Assert(steps.Count >= 2 && visited.Count == steps.Count, "A subsequent check is reachable for " + flow.Id);

            void Visit(string id)
            {
                Assert(!visiting.Contains(id), "The guided workflow has no cycles: " + flow.Id);
                if (!visited.Add(id)) return;
                visiting.Add(id);
                foreach (var next in steps[id].Outcomes.Select(outcome => outcome.NextStep).OfType<string>())
                    Visit(next);
                visiting.Remove(id);
            }
        }
        Console.WriteLine($"PASS: {flows.Count} troubleshooting workflows, {cases.Length} specific scenarios and ten reference chapters.");
    }

    private static void CheckCatalog()
    {
        var entries = TroubleshootingCatalog.Entries;
        var chapterEntries = entries.Where(entry => entry.Performance is not null).ToArray();
        Assert(chapterEntries.Length >= 150 &&
            chapterEntries.Select(entry => entry.Performance!.Chapter).Distinct().Order().SequenceEqual(Enumerable.Range(1, 10)),
            "The performance catalog can be traced to all ten chapters.");
        Assert(chapterEntries.Single(entry => entry.Id == "max-power-baseline").Provenance.Contains("PDF s. 28–33") &&
            chapterEntries.Count(entry => entry.Query is not null) == 6 &&
            chapterEntries.Single(entry => entry.Id == "max-power-os-edition").Query?.Mode == GaiaShellMode.Clish &&
            chapterEntries.Single(entry => entry.Id == "max-power-path-violations").Query?.Mode == GaiaShellMode.Expert,
            "Printed and PDF pagination and the Clish/Expert read-only list are verified.");
        Assert(chapterEntries.Where(entry => entry.Performance!.Use is not (PerformanceUse.ReadOnly or PerformanceUse.Manual))
            .All(entry => !entry.HasUsableCommand && entry.Query is null) &&
            chapterEntries.Single(entry => entry.Id == "max-power-cdp-view") is { Query: null, HasUsableCommand: true },
            "Historical, neighboring-device and change entries cannot be staged or executed; manual diagnostics require deliberate entry.");
        Console.WriteLine($"Max Power: {chapterEntries.Length} records, ten chapters and six source-checked read-only queries.");
        Assert(entries.Count >= 60 && entries.Count(entry => entry.Operation.HasValue) == Enum.GetValues<GaiaReadOperation>().Length,
            "Every read operation is documented and the catalog includes reference material.");
        Assert(entries.Any(entry => entry.Version == "R77.30") &&
            entries.Any(entry => entry.Version == "R82.20"), "Historical and current source indexes.");
        Assert(entries.All(entry => TroubleshootingTopic.All.Skip(1).Count(topic => topic.Includes(entry.Category)) == 1),
            "Every catalog entry appears under one troubleshooting topic.");
        Assert(entries.Count(entry => entry.WorkbookCell is not null) > 600 &&
            entries.Any(entry => entry.WorkbookCell is not null && entry.Query?.Mode == GaiaShellMode.Expert),
            "The workbook contributes historical entries, including approved Expert queries.");
        Assert(GaiaSessionQuery.FromWorkbook("fw ctl pstat", null)?.Mode == GaiaShellMode.Expert &&
            GaiaSessionQuery.FromWorkbook("fw ctl pstat; reboot", null) is null,
            "Catalog execution matches complete, explicitly approved commands.");
        var workbook = entries.Where(entry => entry.WorkbookCell is not null).ToArray();
        Console.WriteLine($"Workbook: {workbook.Length} entries, {workbook.Count(entry => entry.Query?.Mode == GaiaShellMode.Clish)} Clish and {workbook.Count(entry => entry.Query?.Mode == GaiaShellMode.Expert)} Expert records executable.");
        Assert(TroubleshootingCatalog.CleanOutput("\u001b[31mUP\u001b[0m\r\n\u202eeth0") == "UP\r\neth0", "Safe display of CLI output.");
        var profile = Profile("gaia.example", PublicKey());
        var start = OpenSshGaiaVersionReader.CreateStartInfo("ssh.exe", ".", "gaia-test", profile, GaiaReadOperation.ClusterState);
        Assert(start.ArgumentList[^1] == "show cluster state", "Only the mapped Clish operation can be executed.");
        Expect<ArgumentOutOfRangeException>(() => GaiaReadOperations.Command((GaiaReadOperation)999));
    }

    private static async Task<int> CheckShellLoopbackAsync(int port, string key, string outcome, string? keyFolder = null)
    {
        using var password = Secret("örnek-fixture");
        var profile = DeviceProfile.Create(Guid.NewGuid(), "Loopback", "127.0.0.1", port, "fixture", key,
            keyFolder is null ? SshAuthentication.Password : SshAuthentication.PublicKey);
        var reader = new SshGaiaVersionReader();
        using var session = keyFolder is null ? await reader.OpenPasswordSessionAsync(profile, default, password)
            : await reader.OpenKeySessionAsync(profile, null, keyFolder, default);
        Assert(session.Mode == GaiaShellMode.Clish && session.IsOpen, "Password opens an interactive Clish channel.");
        Assert(session.InitialOutput.EndsWith("lab> "), "Transcript starts with the remote prompt.");
        var terminalOutput = new System.Collections.Concurrent.ConcurrentQueue<string>();
        session.TerminalOutput += (_, output) => terminalOutput.Enqueue(output);
        var version = GaiaSessionQuery.FromOperation(GaiaReadOperation.Version);
        var uptime = GaiaSessionQuery.FromOperation(GaiaReadOperation.Uptime);
        var expert = GaiaSessionQuery.FromWorkbook("fw ctl pstat", GaiaShellMode.Expert)!;
        Assert(GaiaVersionParser.Parse(await session.RunAsync(version, default)).Build == "987", "First Clish query.");
        Assert((await session.RunAsync(uptime, default)).Contains("fixture uptime"), "Second query on the same connection.");

        if (outcome is "transferred" or "transferred-eof")
        {
            if (outcome == "transferred-eof")
            {
                var partial = await session.RunTransferredCommandAsync("show closing fixture").WaitAsync(TimeSpan.FromSeconds(6));
                Assert(partial is { End: TerminalCommandEnd.SessionClosed, Output: "last fixture line" }, "Remote close preserves output already received.");
            }
            else
            {
                var output = await session.RunTransferredCommandAsync("show fixture status").WaitAsync(TimeSpan.FromSeconds(6));
                Assert(output is { End: TerminalCommandEnd.PromptReturned, Output: "custom fixture output" },
                    "A transferred command retains clean output without the echoed command or prompt.");
                var noEcho = await session.RunTransferredCommandAsync("show fixture label").WaitAsync(TimeSpan.FromSeconds(6));
                Assert(noEcho.Output == "Result for show fixture label", "Output ending with the command text is not mistaken for an echoed command.");
                var running = session.RunTransferredCommandAsync("hold");
                await WaitUntilAsync(() => string.Concat(terminalOutput).Contains("fixture running"), () => "Output did not stream while recording.");
                Assert(!running.IsCompleted, "The capture waits for a prompt while terminal output remains live.");
                await session.SendTerminalInputAsync("\u0003");
                var interrupted = await running.WaitAsync(TimeSpan.FromSeconds(6));
                Assert(interrupted.End == TerminalCommandEnd.Interrupted && interrupted.Output.Contains("fixture running"),
                    "Ctrl+C preserves the output collected before interruption.");
                Assert((await session.RunAsync(uptime, default)).Contains("fixture uptime"), "Normal catalog queries still share the open shell.");
            }
            Console.WriteLine("PASS: transferred command " + outcome);
            return 0;
        }

        if (outcome is "manual" or "manual-key")
        {
            var output = new System.Collections.Concurrent.ConcurrentQueue<string>();
            session.TerminalOutput += (_, value) => output.Enqueue(value);
            await session.ResizeTerminalAsync(133, 42);
            await session.SendTerminalInputAsync("show fixture status");
            Assert(!session.TerminalReady, "A command line being edited suspends catalog execution.");
            try
            {
                await session.RunAsync(uptime, default);
                throw new InvalidOperationException("A catalog command should never overwrite manual input.");
            }
            catch (GaiaReadException exception) when (exception.Issue == RunIssue.TerminalBusy) { }
            await session.SendTerminalInputAsync("\r");
            await WaitUntilAsync(() => session.TerminalReady, () => "Manual query returned no prompt.");
            Assert(string.Concat(output).Contains("\u001b[32mcustom fixture output\u001b[0m"), "Non-catalog command returns streaming ANSI output.");
            await session.SendTerminalInputAsync("hold\r");
            await WaitUntilAsync(() => string.Concat(output).Contains("fixture running"), () => "Streaming output did not arrive.");
            await session.SendTerminalInputAsync("\u0003");
            await WaitUntilAsync(() => session.TerminalReady, () => "Terminal did not recover after Ctrl+C.");
            Assert((await session.RunAsync(uptime, default)).Contains("fixture uptime"), "Managed query reuses the same channel after manual input.");
            Console.WriteLine("PASS: end-to-end interactive terminal " + outcome);
            return 0;
        }

        if (outcome == "remote-close")
        {
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            session.Closed += (_, _) => closed.TrySetResult();
            try
            {
                await session.RunAsync(GaiaSessionQuery.FromOperation(GaiaReadOperation.Interfaces), default);
                throw new InvalidOperationException("A query should detect a closed shell.");
            }
            catch (GaiaReadException exception) when (exception.Issue == RunIssue.SessionClosed)
            {
            }
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(4));
            Assert(!session.IsOpen, "Server closure invalidates the session and notifies clients.");
            Console.WriteLine("PASS: persistent shell remote-close");
            return 0;
        }

        if (outcome == "expert-variant")
        {
            await WaitUntilAsync(() => string.Concat(terminalOutput).Contains("fixture notice"), () => "Missing asynchronous message.");
            await session.SendTerminalInputAsync("\u001b[1;2R");
            Assert(session.TerminalReady, "A notice and terminal cursor reply do not block Expert.");
        }
        if (outcome == "manual-expert")
        {
            await session.SendTerminalInputAsync("ex");
            await session.SendTerminalInputAsync("pert");
            await session.SendTerminalInputAsync("\r");
        }
        else
        {
            await session.ChangeModeAsync(GaiaShellMode.Expert, default);
        }

        if (outcome != "unavailable-expert")
            await WaitUntilAsync(() => session.ExpertPasswordPending, () => "The device did not reach the Expert challenge.");
        if (outcome == "expert-variant")
            await session.ResizeTerminalAsync(133, 42);
        if (outcome == "cancel-expert")
            await session.SendTerminalInputAsync("\u0003");
        if (outcome is "bad-expert" or "retry-expert")
            await session.SendTerminalInputAsync("wrong-fixture\r");

        bool entersExpert = outcome is "success" or "bash-first" or "expert-variant" or "manual-expert" or "retry-expert";
        if (entersExpert)
        {
            if (outcome == "retry-expert")
                await WaitUntilAsync(() => string.Concat(terminalOutput).Contains("Expert mode password:"), () => "Device retry prompt was not shown.");
            await session.SendTerminalInputAsync("expert-");
            await session.SendTerminalInputAsync("fixture");
            Assert(session.ExpertPasswordPending && !session.TerminalReady, "Typing alone does not submit or exit the prompt.");
            await session.SendTerminalInputAsync("\r");
            await WaitUntilAsync(() => session.TerminalReady && session.Mode == GaiaShellMode.Expert, () => "The device did not confirm Expert.");
            if (outcome == "expert-variant")
                await session.ResizeTerminalAsync(133, 42);
            Assert((await session.RunAsync(expert, default)).Contains("fixture kernel"), "Expert command output.");
            Assert(GaiaVersionParser.Parse(await session.RunAsync(version, default)).Build == "987" &&
                session.Mode == GaiaShellMode.Expert, "Clish query works from the same Expert shell.");
            Assert((await session.RunAsync(expert, default)).Contains("fixture kernel"), "The next Expert command needs no password.");
            await session.ChangeModeAsync(GaiaShellMode.Clish, default);
        }
        await WaitUntilAsync(() => session.TerminalReady && session.Mode == GaiaShellMode.Clish, () => "Clish did not return.");
        Assert((await session.RunAsync(uptime, default)).Contains("fixture uptime"), "Clish remains available on the same SSH connection.");
        var captured = string.Concat(terminalOutput);
        Assert(!captured.Contains("expert-fixture") && !captured.Contains("wrong-fixture"), "Expert credentials, even when echoed by SSH, never pass to the transcript.");
        if (outcome == "unavailable-expert")
            Assert(captured.Contains("Expert password is not configured"), "The device explains the unavailable Expert mode.");
        Console.WriteLine("PASS: persistent shell " + outcome);
        return 0;
    }

    private static SecureString Secret(string sample)
    {
        var result = new SecureString();
        foreach (char character in sample)
            result.AppendChar(character);
        return result;
    }

    private static async Task CheckOpenSshAsync(string folder)
    {
        string executable = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");
        var profile = Profile("gaia.example", PublicKey());
        Assert(SshPasswordAttempt.IsPasswordPrompt("Password:", isEchoed: false) &&
            SshPasswordAttempt.IsPasswordPrompt("Password for admin:", isEchoed: false) &&
            !SshPasswordAttempt.IsPasswordPrompt("Password:", isEchoed: true) &&
            !SshPasswordAttempt.IsPasswordPrompt("Verification code:", isEchoed: false),
            "Only a concealed password prompt can receive the stored password.");
        var publicKey = Convert.FromBase64String(profile.HostPublicKey.Split(' ')[1]);
        Assert(SshGaiaVersionReader.MatchesHostKey(publicKey, publicKey), "Password transport accepts the pinned key.");
        var changedKey = publicKey.ToArray();
        changedKey[^1] ^= 1;
        Assert(!SshGaiaVersionReader.MatchesHostKey(publicKey, changedKey), "Password transport rejects another key.");
        Assert(SshGaiaVersionReader.AcceptsHostKeyAlgorithm("ssh-rsa", "rsa-sha2-512") &&
            !SshGaiaVersionReader.AcceptsHostKeyAlgorithm("ssh-rsa", "ssh-rsa") &&
            !SshGaiaVersionReader.AcceptsHostKeyAlgorithm("ssh-ed25519", "ecdsa-sha2-nistp256"),
            "Password transport negotiates the pinned key type and modern RSA signatures.");
        var start = OpenSshGaiaVersionReader.CreateStartInfo(executable, folder, "tracekite-test", profile);
        Assert(start.ArgumentList.TakeLast(3).SequenceEqual(["--", "gaia.example", "show version all"]) &&
            start.ArgumentList.Contains("StrictHostKeyChecking=yes") &&
            start.ArgumentList.Contains("GlobalKnownHostsFile=none"), "Fixed, pinned OpenSSH invocation.");
        if (File.Exists(executable))
        {
            string empty = Path.Combine(folder, "ssh_config");
            await File.WriteAllTextAsync(empty, "");
            start.ArgumentList.Insert(0, "-G");
            var effective = await OpenSshGaiaVersionReader.RunAsync(start, TimeSpan.FromSeconds(5), default);
            Assert(effective.Contains("stricthostkeychecking true") &&
                effective.Contains("userknownhostsfile known_hosts") &&
                effective.Contains("globalknownhostsfile none") &&
                effective.Contains("preferredauthentications publickey") &&
                effective.Contains("batchmode yes"), "Installed OpenSSH effective configuration.");
        }

        var budget = TimeSpan.FromSeconds(5);
        Assert((await OpenSshGaiaVersionReader.RunAsync(FixtureProcess("complete"), budget, default))
            .Contains("Product version"), "Transport returns stdout on success.");
        await ExpectIssueAsync(RunIssue.HostKeyRejected, FixtureProcess("bad-host-key"), budget);
        await ExpectIssueAsync(RunIssue.AuthenticationFailed, FixtureProcess("denied"), budget);
        await ExpectIssueAsync(RunIssue.CommandRejected, FixtureProcess("rejected"), budget);
        await ExpectIssueAsync(RunIssue.OutputLimit, FixtureProcess("large"), budget);
        await ExpectIssueAsync(RunIssue.TimedOut, FixtureProcess("waiting"), TimeSpan.FromMilliseconds(250));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
        await ExpectAsync<OperationCanceledException>(() =>
            OpenSshGaiaVersionReader.RunAsync(FixtureProcess("waiting"), budget, cancellation.Token));
    }

    private static async Task<int> CheckPasswordLoopbackAsync(int port, string key, string outcome)
    {
        using var password = new SecureString();
        foreach (char character in outcome is "bad-password" or "keyboard-bad-password" or "both-bad-password"
            ? "incorrect-fixture" : "örnek-fixture")
            password.AppendChar(character);
        bool firstUse = outcome is "first-use" or "declined" or "changed-after-approval";
        var profile = DeviceProfile.Create(Guid.NewGuid(), "Loopback", "127.0.0.1", port, "fixture", firstUse ? null : key,
            SshAuthentication.Password);
        bool asked = false;
        ConfirmSshHost? confirm = firstUse ? (identity, _) =>
        {
            var expected = (profile with { HostPublicKey = key }).Validate();
            Assert(!asked && expected.HostKeyFingerprint == identity.Fingerprint &&
                expected.HostPublicKey == identity.PublicKey, "The password-free discovery reports the expected host fingerprint.");
            asked = true;
            return Task.FromResult(outcome != "declined");
        } : null;
        try
        {
            var reader = new SshGaiaVersionReader();
            if (outcome == "verify-only")
            {
                await reader.VerifyPasswordAsync(profile, default, password, confirm);
            }
            else
            {
                var result = await reader.ReadAsync(profile, default, password, confirm);
                Assert((outcome is "success" or "first-use" or "keyboard-success") &&
                    GaiaVersionParser.Parse(result) is { Build: "987", Status: RunStatus.Complete }, "Password loopback result.");
            }
        }
        catch (GaiaReadException exception) when (outcome switch
        {
            "bad-password" or "keyboard-bad-password" or "both-bad-password" => exception.Issue == RunIssue.AuthenticationFailed,
            "additional-factor" => exception.Issue == RunIssue.AdditionalAuthenticationRequired,
            "password-unavailable" => exception.Issue == RunIssue.PasswordMethodUnavailable,
            "bad-key" => exception.Issue == RunIssue.HostKeyRejected,
            "changed-after-approval" => exception.Issue == RunIssue.HostKeyRejected,
            "declined" => exception.Issue == RunIssue.HostKeyNotConfirmed,
            _ => false
        })
        {
        }
        Assert(asked == firstUse, "First connection approval occurs only for a missing pin.");
        Console.WriteLine("PASS: password loopback " + outcome);
        return 0;
    }

    private static ProcessStartInfo FixtureProcess(string mode)
    {
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException();
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        if (string.Equals(Path.GetFileNameWithoutExtension(executable), "dotnet", StringComparison.OrdinalIgnoreCase))
            info.ArgumentList.Add(typeof(Program).Assembly.Location);
        info.ArgumentList.Add("--fixture-process");
        info.ArgumentList.Add(mode);
        return info;
    }

    private static int SimulateProcess(string mode)
    {
        switch (mode)
        {
            case "complete":
                Console.Write(Fixture);
                return 0;
            case "bad-host-key":
                Console.Error.WriteLine("Host key verification failed.");
                return 255;
            case "denied":
                Console.Error.WriteLine("Permission denied (publickey).");
                return 255;
            case "large":
                Console.Write(new string('0', 70000));
                return 0;
            case "waiting":
                Thread.Sleep(TimeSpan.FromSeconds(10));
                return 0;
            default:
                return 1;
        }
    }

    private static async Task ExpectIssueAsync(RunIssue issue, ProcessStartInfo process, TimeSpan budget)
    {
        try { await OpenSshGaiaVersionReader.RunAsync(process, budget, default); }
        catch (GaiaReadException exception) when (exception.Issue == issue) { return; }
        throw new InvalidOperationException($"Expected transport issue {issue}.");
    }

    private static void CheckParsing()
    {
        var parsed = GaiaVersionParser.Parse(Fixture);
        Assert(parsed == new GaiaVersion("R82.20", "987", "4.18.0-372.9.1cpx86_64", "64-bit"), "Gaia fixture.");
        Assert(GaiaVersionParser.Parse(Fixture.Replace("\n", "\r\n")) == parsed, "CRLF normalization.");
        Assert(GaiaVersionParser.Parse("banner only").Status == RunStatus.Unrecognized, "Unrecognized output.");
        Assert(GaiaVersionParser.Parse("Product version: Check Point Gaia R82").Status == RunStatus.Partial, "Partial data.");
        Assert(GaiaVersionParser.Parse(Fixture + "\nOS build 42").Build is null, "Conflicting build.");
        Assert(GaiaVersionParser.Parse(Fixture.Replace("987", "987\u001b[0m")).Build is null, "Unsafe value is excluded.");
        Assert(GaiaVersionParser.Parse(Fixture.Replace("64-bit", "token=private")).Edition is null, "Unexpected field is excluded.");
    }

    private static void CheckProfiles()
    {
        var profile = Profile("Gaia.Example", PublicKey());
        Assert(profile.Host == "gaia.example" && profile.HostKeyFingerprint?.StartsWith("SHA256:") == true, "Host and fingerprint.");
        Assert(Profile("2001:db8::103").Host == "2001:db8::103", "IPv6 support.");
        Assert(Profile("192.0.2.10").Host == "192.0.2.10", "IPv4 support.");
        foreach (string target in new[] { "ssh://gaia", "-ProxyCommand=cmd", "127.1", "test;echo", "not_valid", "192.0.2.256" })
            Expect<ArgumentException>(() => Profile(target));
        Expect<ArgumentException>(() => Profile("gaia.example", PublicKey() + "\nfoo"));
        Expect<ArgumentException>(() => Profile("gaia.example", PublicKey().Replace("ssh-ed25519", "ssh-rsa")));
        Expect<ArgumentException>(() => DeviceProfile.Create(Guid.NewGuid(), "Lab", "gaia.example", 0, "operator", null));
    }

    private static async Task CheckStorageAndRunsAsync(string path)
    {
        var store = new JsonWorkspaceStore(path);
        IWorkspaceStore saved = store;
        var profile = Profile("gaia.example");
        var second = Profile("second.example");
        await Task.WhenAll(saved.SaveProfileAsync(profile, null), saved.SaveProfileAsync(second, null));
        var reopened = new JsonWorkspaceStore(path);
        Assert((await ((IWorkspaceStore)reopened).LoadProfilesAsync()).Count == 2, "Concurrent create and reopen.");
        var edited = profile with { Name = "R82.20 test" };
        await saved.SaveProfileAsync(edited, profile);
        await ExpectAsync<ProfileConflictException>(() => saved.SaveProfileAsync(profile with { Name = "Stale edit" }, profile));
        Assert((await saved.LoadProfilesAsync()).Contains(edited), "Stale update preserves newer profile.");

        var reader = new FixtureReader();
        var useCase = new ReadGaiaVersion(reader, saved);
        var sample = await useCase.RunAsync(profile, EvidenceSource.Sample);
        Assert(sample.Status == RunStatus.Complete && sample.ProfileId is null && reader.CallCount == 0, "Sample is offline.");
        var fixture = await useCase.RunAsync(profile, EvidenceSource.SshClish);
        Assert(fixture is { Status: RunStatus.Complete, Version.Build: "987" } && fixture.ProfileId == profile.Id, "Mocked SSH result.");
        Assert(!reader.ReceivedPassword, "SSH key mode does not use a password.");
        var noTrust = await new ReadGaiaVersion(new SshGaiaVersionReader(), saved)
            .RunAsync(profile, EvidenceSource.SshClish);
        Assert(noTrust is { Status: RunStatus.Failed, Issue: RunIssue.TrustRequired }, "Trust gate before network.");
        var passwordProfile = profile with { Authentication = SshAuthentication.Password, HostPublicKey = PublicKey() };
        var missingPassword = await useCase.RunAsync(passwordProfile, EvidenceSource.SshClish);
        Assert(missingPassword.Issue == RunIssue.PasswordRequired && reader.CallCount == 1, "Empty password is rejected before SSH.");
        using var password = new SecureString();
        password.AppendChar('a');
        var withoutPin = await useCase.RunAsync(passwordProfile with { HostPublicKey = "" },
            EvidenceSource.SshClish, password: password);
        Assert(withoutPin.Issue == RunIssue.TrustRequired && reader.CallCount == 1, "Password mode also requires host trust.");
        var passwordResult = await useCase.RunAsync(passwordProfile, EvidenceSource.SshClish, password: password);
        Assert(passwordResult.Status == RunStatus.Complete && reader.ReceivedPassword, "Password is passed only to the password run.");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var cancellation = await useCase.RunAsync(profile, EvidenceSource.SshClish, cancelled.Token);
        Assert(cancellation.Status == RunStatus.Cancelled && reader.CallCount == 2, "Cancellation before starting provider.");
        var records = await ((IWorkspaceStore)reopened).LoadRunsAsync();
        Assert(records.Count == 7 && records.Select(record => record.RunId).Distinct().Count() == 7, "Persistent run records.");
        var log = await File.ReadAllTextAsync(Path.Combine(path, "runs.json"));
        Assert(!log.Contains("gaia.example") && !log.Contains("[Expert@lab"), "History excludes endpoint and raw output.");

        string profileFile = Path.Combine(path, "profiles.json");
        const string invalid = """{"schemaVersion": 99, "items": []}""";
        await File.WriteAllTextAsync(profileFile, invalid);
        await ExpectAsync<InvalidDataException>(() => saved.SaveProfileAsync(profile, null));
        Assert(await File.ReadAllTextAsync(profileFile) == invalid, "Unsupported schema is preserved.");
        await File.WriteAllTextAsync(profileFile, """
            {"schemaVersion":1,"items":[{"id":"c90a5910-8389-482d-b04b-d8971e8e1602","name":"Legacy","host":"gaia.example","port":22,"username":"operator","hostPublicKey":""}]}
            """);
        Assert((await saved.LoadProfilesAsync()).Single().Authentication == SshAuthentication.PublicKey,
            "Profiles from before password support retain public-key authentication.");
    }

    private static void CheckDesktop(string path, string screenshot)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var app = new App();
        app.InitializeComponent();
        var store = new JsonWorkspaceStore(path);
        var reader = new FixtureReader();
        var transfer = new FixtureTransfer();
        var viewModel = new WorkspaceViewModel(store, new ReadGaiaVersion(reader, store), reader, transfer);
        var window = new MainWindow(viewModel);
        PumpUntil(viewModel.LoadAsync());
        var name = Find<TextBox>(window, "ProfileNameInput");
        var host = Find<TextBox>(window, "HostInput");
        var user = Find<TextBox>(window, "UsernameInput");
        var save = Find<Button>(window, "SaveButton");
        var query = Find<Button>(window, "SampleButton");
        var live = Find<Button>(window, "LiveButton");
        name.Text = "Gaia laboratuvarı";
        host.Text = "gaia.example";
        user.Text = "operator";
        ClickAndWait(save, viewModel);
        Assert(viewModel.Profiles.Count == 1 && viewModel.SelectedProfile?.Host == "gaia.example", "WPF profile saved through bindings.");
        Assert(!live.IsEnabled, "No network button for unpinned profile.");
        ClickAndWait(query, viewModel);
        Assert(viewModel.Release == "R82.20" && viewModel.History.Count == 1 && viewModel.EvidenceLabel == "Örnek veri",
            "WPF sample button feeds result and history.");
        var key = Find<TextBox>(window, "HostKeyInput");
        key.Text = PublicKey();
        ClickAndWait(save, viewModel);
        Assert(live.IsEnabled, "A saved verified key enables SSH.");
        host.Text = "changed.example";
        Assert(!live.IsEnabled, "An unsaved endpoint cannot use saved trust.");
        ClickAndWait(save, viewModel);
        Assert(viewModel.SelectedProfile?.Host == "gaia.example" && !live.IsEnabled, "Trust is bound to the saved endpoint.");
        host.Text = "gaia.example";
        key.Text = "";
        ClickAndWait(save, viewModel);
        Assert(!live.IsEnabled, "Removing the key disables SSH.");
        var method = Find<ComboBox>(window, "AuthenticationInput");
        var passwordPanel = Find<StackPanel>(window, "PasswordPanel");
        var password = Find<PasswordBox>(window, "QueryPasswordInput");
        Assert(viewModel.ConnectionSecretLabel.StartsWith("Anahtar"), "Key authentication offers an optional passphrase.");
        method.SelectedIndex = 1;
        ClickAndWait(save, viewModel);
        var connect = Find<Button>(window, "ConnectButton");
        Assert(connect.IsEnabled && !live.IsEnabled && string.IsNullOrEmpty(viewModel.SelectedProfile?.HostPublicKey),
            "Password mode is ready to connect without a pasted key.");
        key.Text = PublicKey();
        ClickAndWait(save, viewModel);
        Assert(passwordPanel.Visibility == Visibility.Visible && connect.IsEnabled && !live.IsEnabled &&
            viewModel.SelectedProfile?.Authentication == SshAuthentication.Password, "Password option is visible and saved.");
        const string mockPassword = "fixture-only";
        password.Password = mockPassword;
        ClickAndWait(connect, viewModel);
        using (var cleared = password.SecurePassword)
            Assert(cleared.Length == 0 && reader.OpenCount == 1 && viewModel.HasOpenSession && live.IsEnabled,
                "The WPF flow opens one reusable Clish session and clears the entered password.");
        var terminalTab = Find<TabItem>(window, "TerminalTab");
        Assert(terminalTab.IsSelected && passwordPanel.Visibility == Visibility.Collapsed, "Connecting takes the operator to the terminal.");
        ClickAndWait(live, viewModel);
        Assert(reader.OpenCount == 1 && viewModel.Release == "R82.20", "The version query uses the open session.");
        Assert(!File.ReadAllText(Path.Combine(path, "profiles.json")).Contains(mockPassword) &&
            !File.ReadAllText(Path.Combine(path, "runs.json")).Contains(mockPassword), "The password is absent from local files.");
        var reopened = new WorkspaceViewModel(store, new ReadGaiaVersion(reader, store), reader);
        PumpUntil(reopened.LoadAsync());
        Assert(reopened.SelectedProfile is { Name: "Gaia laboratuvarı", Authentication: SshAuthentication.Password } &&
            reopened.History.Count == 2, "WPF workspace reopens with the saved authentication method.");
        var catalog = Find<TabItem>(window, "TroubleshootingTab");
        catalog.IsSelected = true;
        var search = Find<TextBox>(window, "CatalogSearchInput");
        viewModel.SelectedTopic = TroubleshootingTopic.All[0];
        viewModel.CatalogVersion = "R82.20";
        search.Text = "show cluster state";
        Assert(viewModel.VisibleDiagnostics.Count == 1 && viewModel.SelectedDiagnostic?.Operation == GaiaReadOperation.ClusterState,
            "Troubleshooting search selects an exact command.");
        ClickAndWait(Find<Button>(window, "RunDiagnosticButton"), viewModel);
        search.Text = "show uptime";
        ClickAndWait(Find<Button>(window, "RunDiagnosticButton"), viewModel);
        Assert(reader.OpenCount == 1 && viewModel.DiagnosticRuns.Count == 2 &&
            viewModel.DiagnosticRuns[1] is { Command: "show cluster state", Output: var clusterOutput } && clusterOutput.Contains("lab-member-1") &&
            viewModel.DiagnosticRuns[0] is { Command: "show uptime", Output: "fixture uptime" },
            "Sequential diagnostics retain each command and output without another login.");
        Assert(Find<Button>(window, "SaveDiagnosticButton").IsEnabled && Find<Button>(window, "SaveTerminalButton").IsEnabled,
            "Separate TXT actions are available when their data is present.");
        var recordsTab = Find<TabItem>(window, "CommandRecordsTab");
        ClickAndWait(Find<Button>(window, "OpenCommandRecordsButton"), viewModel);
        Assert(recordsTab.IsSelected && viewModel.SelectedCommandRun?.Command == "show uptime" &&
            Find<Button>(window, "SaveCommandRecordButton").IsEnabled && Find<Button>(window, "SaveAllCommandRecordsButton").IsEnabled,
            "The selected result opens in Command Records with individual and combined export.");
        catalog.IsSelected = true;
        Assert(Find<TextBlock>(window, "HostKeyInfo").ToolTip is ToolTip, "Host key help is wired.");

        viewModel.CatalogVersion = "R81’e kadar · Çalışma kitabı";
        search.Text = "fw ctl pstat";
        viewModel.CatalogMode = CatalogShell.Clish;
        Assert(viewModel.VisibleDiagnostics.Count == 0, "The Clish filter excludes Expert commands.");
        viewModel.CatalogMode = CatalogShell.Expert;
        Assert(viewModel.VisibleDiagnostics.Any(entry => entry.Query?.Mode == GaiaShellMode.Expert && entry.WorkbookCell is not null),
            "Workbook commands are searchable and mark Expert mode and provenance.");
        viewModel.SelectedDiagnostic = viewModel.VisibleDiagnostics.First(entry => entry.Query?.Mode == GaiaShellMode.Expert);
        ClickAndWait(Find<Button>(window, "PrepareDiagnosticButton"), viewModel);
        Assert(terminalTab.IsSelected && Find<TextBox>(window, "CommandDraftInput").Text == viewModel.SelectedDiagnostic.Command &&
            reader.Session?.ManualInput is null, "Preparing a catalog command does not send it to the device.");
        ClickAndWait(Find<Button>(window, "InsertDraftButton"), viewModel);
        var transferred = Find<TextBox>(window, "TransferredCommandInput");
        Assert(transferred.Text == viewModel.SelectedDiagnostic.Command && reader.Session?.ManualInput is null &&
            viewModel.DiagnosticRuns.Count == 2, "Transferring opens the terminal input row without executing or logging the draft.");
        Assert(!Find<Button>(window, "RunTransferredButton").IsEnabled, "An Expert draft cannot run from Clish.");
        catalog.IsSelected = true;
        viewModel.CatalogMode = CatalogShell.Clish;
        viewModel.CatalogVersion = "R82.20";
        search.Text = "show uptime";
        ClickAndWait(Find<Button>(window, "PrepareDiagnosticButton"), viewModel);
        ClickAndWait(Find<Button>(window, "InsertDraftButton"), viewModel);
        transferred.Text = "show fixture edited";
        ClickAndWait(Find<Button>(window, "RunTransferredButton"), viewModel);
        Assert(viewModel.DiagnosticRuns.Count == 3 && viewModel.LastTerminalCommandRun is
            { Command: "show fixture edited", Output: "fixture transferred output" }, "The edited command and its output form one record.");
        var openTerminalRecord = Find<Button>(window, "OpenTerminalCommandRecordButton");
        Assert(openTerminalRecord.Visibility == Visibility.Visible, "The terminal offers a shortcut to the completed output.");
        ClickAndWait(openTerminalRecord, viewModel);
        Assert(recordsTab.IsSelected && viewModel.SelectedCommandRun == viewModel.LastTerminalCommandRun &&
            Find<Button>(window, "SaveCommandRecordButton").IsEnabled, "The terminal opens the correct individually exportable record.");
        ClickAndWait(Find<Button>(window, "ReviewRecordedOutputButton"), viewModel);
        Assert(Find<TabItem>(window, "ModelTab").IsSelected &&
            Find<TextBox>(window, "ModelContextInput").Text == "show fixture edited\n\nfixture transferred output" &&
            Find<TextBox>(window, "ModelResponseOutput").Text.Length == 0, "Review opens an editable preview without sending it.");
        var files = Find<TabItem>(window, "FilesTab");
        files.IsSelected = true;
        Find<TextBox>(window, "RemoteFileInput").Text = "/var/log/fixture.pcap";
        Assert(Find<Button>(window, "UploadFileButton").IsEnabled && Find<Button>(window, "DownloadFileButton").IsEnabled &&
            Find<Button>(window, "OpenRemoteCaptureButton").IsEnabled, "File actions are available for a connected device and a file path.");
        using (var credential = new SecureString())
        using (var capture = new MemoryStream())
        {
            PumpUntil(viewModel.TransferFileAsync(GaiaTransferProtocol.Scp, "/var/log/fixture.pcap", capture,
                upload: false, null, SshAuthentication.Password, credential, new Progress<long>(), default));
            Assert(transfer.Target is { Host: "gaia.example", Username: "operator" } &&
                transfer.ReceivedSessionCredential && reader.OpenCount == 1, "File transfer uses the pinned host and the session credential.");
            window.ShowCapture(PacketCapture.Read(capture), "fixture.pcap");
        }
        Assert(Find<DataGrid>(window, "CaptureGrid").Items.Count == 1 &&
            Find<TextBox>(window, "CapturePacketDetails").Text.Contains("TCP"), "Capture packet rows and details render.");
        Find<TextBox>(window, "CaptureFilterInput").Text = "UDP";
        Assert(Find<DataGrid>(window, "CaptureGrid").Items.Count == 0, "Protocol filtering updates packet rows.");
        Find<TextBox>(window, "CaptureFilterInput").Text = "";
        terminalTab.IsSelected = true;

        var expert = Find<Button>(window, "EnterExpertButton");
        ClickAndWait(expert, viewModel);
        Assert(viewModel.ExpertPasswordPending && viewModel.CanSendTerminalInput && terminalTab.IsSelected,
            "The terminal stays writable during the device's Expert prompt.");
        PumpUntil(viewModel.SendTerminalInputAsync("fixture-expert-only\r"));
        Assert(reader.Session?.Mode == GaiaShellMode.Expert && !viewModel.ExpertPasswordPending,
            "The Expert password goes through the terminal input path.");
        catalog.IsSelected = true;
        var content = (FrameworkElement)window.Content;
        content.DataContext = viewModel;
        window.Content = null;
        SaveLayout(content, screenshot);
        recordsTab.IsSelected = true;
        SaveLayout(content, Path.Combine(Path.GetDirectoryName(screenshot)!, "command-records.png"));
        terminalTab.IsSelected = true;
        SaveLayout(content, Path.Combine(Path.GetDirectoryName(screenshot)!, "workspace-terminal.png"));
        files.IsSelected = true;
        Find<DataGrid>(window, "CaptureGrid").SelectedIndex = 0;
        SaveLayout(content, Path.Combine(Path.GetDirectoryName(screenshot)!, "files-pcap.png"));
        Find<TabItem>(window, "ModelTab").IsSelected = true;
        SaveLayout(content, Path.Combine(Path.GetDirectoryName(screenshot)!, "model-review.png"));
        viewModel.Disconnect();
        Assert(!Find<Button>(window, "DownloadFileButton").IsEnabled, "Disconnecting disables device file actions.");
        string transcriptPath = Path.Combine(path, "oturum.txt");
        string diagnosticPath = Path.Combine(path, "sonuc.txt");
        string transferredPath = Path.Combine(path, "aktarilan-komut.txt");
        File.WriteAllText(transcriptPath, "old text");
        PumpUntil(TerminalTextExport.WriteAsync(transcriptPath, viewModel.TerminalExportText()));
        PumpUntil(TerminalTextExport.WriteAsync(diagnosticPath, string.Join("\n\n", viewModel.DiagnosticRuns.Reverse().Select(run => run.ExportText()))));
        PumpUntil(TerminalTextExport.WriteAsync(transferredPath, viewModel.LastTerminalCommandRun!.ExportText()));
        Assert(File.ReadAllText(transcriptPath) == "Gaia doğrulandı\r\nfixture> show fixture edited\r\nfixture transferred output\r\nfixture> " &&
            File.ReadAllBytes(transcriptPath).Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }),
            "TXT export preserves session output after closing, strips ANSI and uses UTF-8.");
        Assert(File.ReadAllText(diagnosticPath).Contains("$ show cluster state\r\n") &&
            File.ReadAllText(diagnosticPath).Contains("$ show uptime\r\n") && !Directory.EnumerateFiles(path, "*.tmp").Any(),
            "Diagnostic export writes a separate snapshot and leaves no temporary file.");
        var exported = File.ReadAllText(transferredPath);
        Assert(exported.Contains("$ show fixture edited\r\nfixture transferred output") && !exported.Contains("$ show cluster state"),
            "Individual TXT export contains only the transferred command and its output.");
    }

    private static void SaveLayout(FrameworkElement content, string path)
    {
        var size = new Size(1210, 810);
        content.Measure(size);
        content.Arrange(new Rect(size));
        content.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var image = File.Create(path);
        encoder.Save(image);
    }

    private static void CheckTerminalUi(string path, bool useFallback = false)
    {
        Directory.CreateDirectory(path);
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        var store = new JsonWorkspaceStore(Path.Combine(path, "data"));
        var reader = new FixtureReader();
        var viewModel = new WorkspaceViewModel(store, new ReadGaiaVersion(reader, store), reader);
        var window = new MainWindow(viewModel) { ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -3000 };
        var terminal = Find<TerminalView>(window, "SessionTerminal");
        terminal.CacheDirectory = Path.Combine(path, "browser-cache");
        if (useFallback)
            File.WriteAllText(terminal.CacheDirectory, "The WebView2 cache path is intentionally a file.");
        var webView = Find<WebView2>(terminal, "Surface");
        try
        {
            window.Show();
            if (!useFallback) CheckWindowChrome(window);
            PumpUntil(viewModel.LoadAsync());
            viewModel.ProfileName = "Gaia fixture";
            viewModel.Host = "gaia.example";
            viewModel.Username = "operator";
            viewModel.HostPublicKey = PublicKey();
            viewModel.Authentication = SshAuthentication.Password;
            PumpUntil(viewModel.SaveProfileAsync());
            Find<PasswordBox>(window, "QueryPasswordInput").Password = "fixture-only";
            ClickAndWait(Find<Button>(window, "ConnectButton"), viewModel);
            if (useFallback)
            {
                var surface = Find<DockPanel>(terminal, "Fallback");
                PumpUntil(WaitUntilAsync(() => surface.IsVisible, () => viewModel.Notice));
                var command = Find<TextBox>(terminal, "FallbackInput");
                command.Text = "show fixture status";
                command.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                    PresentationSource.FromVisual(command), 0, System.Windows.Input.Key.Enter) { RoutedEvent = UIElement.PreviewKeyDownEvent });
                Assert(reader.Session?.ManualInput == "show fixture status\r", "The fallback sends commands over the open session.");
                ClickAndWait(Find<Button>(window, "EnterExpertButton"), viewModel);
                var password = Find<PasswordBox>(terminal, "FallbackPassword");
                PumpUntil(WaitUntilAsync(() => password.IsVisible && password.IsEnabled, () => "The CLI input row did not mask the Expert password."));
                password.Password = "fixture-expert-only";
                password.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                    PresentationSource.FromVisual(password), 0, System.Windows.Input.Key.Enter) { RoutedEvent = UIElement.PreviewKeyDownEvent });
                Assert(viewModel.InExpert && !viewModel.TerminalExportText().Contains("fixture-expert-only"),
                    "Expert works from the native input row without adding the credential to the transcript.");
                Console.WriteLine("PASS: CLI line mode sends commands and Expert input when WebView2 is unavailable.");
                return;
            }
            PumpUntil(WaitUntilAsync(() => terminal.IsReady, () => viewModel.Notice));
            terminal.Write("show fixture status\r\n\u001b[32mREADY\u001b[0m\r\nfixture> ");
            PumpUntil(Task.Delay(200));
            var content = webView.CoreWebView2.ExecuteScriptAsync("document.querySelector('.xterm-rows')?.innerText");
            PumpUntil(content);
            Assert(content.Result.Contains("fixture") && content.Result.Contains("READY"), "The embedded VT surface renders the interactive prompt and ANSI output.");

            var input = webView.CoreWebView2.ExecuteScriptAsync("document.querySelector('.xterm-helper-textarea').focus(); document.querySelector('.xterm-helper-textarea').dispatchEvent(new KeyboardEvent('keydown', {key:'Enter', code:'Enter', keyCode:13, bubbles:true}));");
            PumpUntil(input);
            PumpUntil(WaitUntilAsync(() => reader.Session?.ManualInput == "\r", () => "Terminal keyboard input did not reach the session."));
            Find<TabItem>(window, "TroubleshootingTab").IsSelected = true;
            viewModel.SelectedTopic = TroubleshootingTopic.All[0];
            viewModel.CatalogVersion = "R82.20";
            viewModel.CatalogSearch = "show uptime";
            ClickAndWait(Find<Button>(window, "PrepareDiagnosticButton"), viewModel);
            ClickAndWait(Find<Button>(window, "InsertDraftButton"), viewModel);
            var staged = Find<TextBox>(window, "TransferredCommandInput");
            PumpUntil(WaitUntilAsync(() => staged.IsVisible && PresentationSource.FromVisual(staged) is not null,
                () => "The transferred command row was not loaded in the terminal."));
            staged.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(staged), 0, System.Windows.Input.Key.Enter) { RoutedEvent = UIElement.PreviewKeyDownEvent });
            Assert(viewModel.LastTerminalCommandRun is { Command: "show uptime", Output: "fixture transferred output" },
                "Enter on the transferred command row produces an individually exportable result.");
            ClickAndWait(Find<Button>(window, "EnterExpertButton"), viewModel);
            Assert(viewModel.ExpertPasswordPending && viewModel.CanSendTerminalInput, "Expert leaves the CLI input bridge enabled.");
            var passwordInput = webView.CoreWebView2.ExecuteScriptAsync("""
                terminal.write('\x1b[?2004h', () => {
                    const passwordClipboard = new DataTransfer();
                    passwordClipboard.setData('text/plain', 'fixture-expert-only');
                    terminal.textarea.dispatchEvent(new ClipboardEvent('paste', { clipboardData: passwordClipboard, bubbles: true }));
                    terminal.input('\r', true);
                });
                """);
            PumpUntil(passwordInput);
            PumpUntil(WaitUntilAsync(() => viewModel.InExpert, () => "Expert input did not pass from xterm to the session."));
            Assert(!viewModel.TerminalExportText().Contains("fixture-expert-only"), "The Expert input is absent from the export.");
            using var screen = File.Create(Path.Combine(path, "terminal-view.png"));
            PumpUntil(webView.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, screen));
            Console.WriteLine("PASS: The embedded CLI forwards keyboard and literal Expert input during bracketed paste.");

            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            Find<Button>(window, "CloseWindowButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(closed.Task);
            Assert(!viewModel.HasOpenSession, "The custom close button closes the shell along with its window.");
        }
        finally { if (window.IsVisible) window.Close(); }
    }

    private static void CheckWindowChrome(MainWindow window)
    {
        var header = Find<Border>(window, "WindowMasthead");
        var maximize = Find<Button>(window, "MaximizeWindowButton");
        var handle = new WindowInteropHelper(window).Handle;
        var normalSize = new Size(window.ActualWidth, window.ActualHeight);
        Assert(window.WindowStyle == WindowStyle.None && System.Windows.Shell.WindowChrome.GetWindowChrome(window) is not null,
            "The WPF content owns the caption while Windows handles drag and resizing.");
        Assert(HitTest(handle, header.PointToScreen(new Point(110, 24))) == 2, "The masthead is the draggable caption.");
        Assert(HitTest(handle, maximize.PointToScreen(new Point(12, 12))) == 1, "Window controls remain clickable within the caption.");
        Assert(HitTest(handle, window.PointToScreen(new Point(2, 190))) == 10, "The left edge remains a native resize grip.");

        maximize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(WaitUntilAsync(() => window.WindowState == WindowState.Maximized, () => "The caption button did not maximize the window."));
        maximize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(WaitUntilAsync(() => window.WindowState == WindowState.Normal, () => "The caption button did not restore the window."));
        Find<Button>(window, "MinimizeWindowButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        PumpUntil(WaitUntilAsync(() => window.WindowState == WindowState.Minimized, () => "The caption button did not minimize the window."));
        SystemCommands.RestoreWindow(window);
        PumpUntil(WaitUntilAsync(() => window.WindowState == WindowState.Normal, () => "Windows did not restore the minimized application."));
        window.UpdateLayout();
        Assert(Math.Abs(window.ActualWidth - normalSize.Width) < 2 && Math.Abs(window.ActualHeight - normalSize.Height) < 2,
            "Restoring the window preserves its normal size.");
        Console.WriteLine("PASS: custom caption drag region, resize edge, window buttons, and restored bounds.");
    }

    private static nint HitTest(nint handle, Point position)
    {
        const uint nonClientHitTest = 0x0084;
        var coordinates = ((int)position.X & 0xffff) | (((int)position.Y & 0xffff) << 16);
        return SendMessage(handle, nonClientHitTest, 0, coordinates);
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint handle, uint message, nint wParam, nint lParam);

    private static async Task WaitUntilAsync(Func<bool> condition, Func<string> failure)
    {
        for (int attempt = 0; attempt < 150 && !condition(); attempt++)
            await Task.Delay(50);
        Assert(condition(), failure());
    }

    private static void ClickAndWait(Button button, WorkspaceViewModel viewModel)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (!viewModel.IsBusy)
            return;
        var completion = new TaskCompletionSource();
        void StatusChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(viewModel.IsBusy) && !viewModel.IsBusy)
                completion.TrySetResult();
        }
        viewModel.PropertyChanged += StatusChanged;
        try { PumpUntil(completion.Task); }
        finally { viewModel.PropertyChanged -= StatusChanged; }
    }

    private static void PumpUntil(Task task)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var bounded = task.WaitAsync(TimeSpan.FromSeconds(10));
        var frame = new DispatcherFrame();
        _ = bounded.ContinueWith(_ => dispatcher.BeginInvoke(() => frame.Continue = false), TaskScheduler.Default);
        Dispatcher.PushFrame(frame);
        bounded.GetAwaiter().GetResult();
    }

    private static T Find<T>(FrameworkElement root, string name) where T : FrameworkElement =>
        (T)(root.FindName(name) ?? throw new InvalidOperationException(name));

    private static DeviceProfile Profile(string host, string? key = null) =>
        DeviceProfile.Create(Guid.NewGuid(), "Gaia", host, 22, "operator", key);

    private static string PublicKey()
    {
        byte[] bytes = new byte[51];
        BinaryPrimitives.WriteInt32BigEndian(bytes, 11);
        Encoding.ASCII.GetBytes("ssh-ed25519", bytes.AsSpan(4));
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(15), 32);
        return "ssh-ed25519 " + Convert.ToBase64String(bytes);
    }

    private static void Assert(bool condition, string description)
    {
        if (!condition)
            throw new InvalidOperationException(description);
    }

    private static void Expect<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static async Task ExpectAsync<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private sealed class FixtureReader : IGaiaCommandReader
    {
        public int CallCount { get; private set; }
        public bool ReceivedPassword { get; private set; }
        public int OpenCount { get; private set; }
        public FixtureSession? Session { get; private set; }
        public GaiaReadOperation LastOperation { get; private set; }

        public Task<string> ReadAsync(DeviceProfile profile, CancellationToken cancellationToken, SecureString? password = null,
            ConfirmSshHost? confirmHost = null, GaiaReadOperation operation = GaiaReadOperation.Version)
        {
            CallCount++;
            ReceivedPassword = password is { Length: > 0 };
            LastOperation = operation;
            return Task.FromResult(operation == GaiaReadOperation.ClusterState ? ClusterFixture : Fixture);
        }

        public Task VerifyPasswordAsync(DeviceProfile profile, CancellationToken cancellationToken, SecureString? password,
            ConfirmSshHost? confirmHost = null) => Task.CompletedTask;

        public Task<IGaiaInteractiveSession> OpenPasswordSessionAsync(DeviceProfile profile,
            CancellationToken cancellationToken, SecureString? password, ConfirmSshHost? confirmHost = null)
        {
            Assert(password is { Length: > 0 }, "Only opening the connection receives the password.");
            OpenCount++;
            Session = new FixtureSession();
            return Task.FromResult<IGaiaInteractiveSession>(Session);
        }

        public Task<IGaiaInteractiveSession> OpenKeySessionAsync(DeviceProfile profile, SecureString? passphrase,
            CancellationToken cancellationToken) => Task.FromResult<IGaiaInteractiveSession>(new FixtureSession());
    }

    private sealed class FixtureSession : IGaiaInteractiveSession
    {
        private readonly StringBuilder expertInput = new();
        private int nicSamples;
        public bool IsOpen { get; private set; } = true;
        public GaiaShellMode Mode { get; private set; }
        public string InitialOutput => "\u001b[32mGaia doğrulandı\u001b[0m\r\nfixture> ";
        public bool TerminalReady => IsOpen && !ExpertPasswordPending;
        public bool ExpertPasswordPending { get; private set; }
        public string? ManualInput { get; private set; }
        public event EventHandler? Closed;
        public event EventHandler<string>? TerminalOutput;
        public event EventHandler? TerminalStateChanged;

        public Task SendTerminalInputAsync(string input)
        {
            if (ExpertPasswordPending)
            {
                expertInput.Append(input);
                if (!input.EndsWith('\r'))
                    return Task.CompletedTask;
                Assert(expertInput.ToString() == "fixture-expert-only\r", "The literal Expert input reaches the PTY without paste wrappers.");
                expertInput.Clear();
                ExpertPasswordPending = false;
                Mode = GaiaShellMode.Expert;
                TerminalStateChanged?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                ManualInput = input;
                TerminalOutput?.Invoke(this, input);
            }
            return Task.CompletedTask;
        }

        public Task ResizeTerminalAsync(int columns, int rows) => Task.CompletedTask;

        public Task<TerminalCommandResult> RunTransferredCommandAsync(string command)
        {
            var output = command == "show route"
                ? "Codes: C - Connected, S - Static\r\nS 0.0.0.0/0 via 192.0.2.1, eth0\r\nC 192.0.2.0/24 is directly connected, eth0"
                : "fixture transferred output";
            TerminalOutput?.Invoke(this, command + "\r\n" + output + "\r\nfixture> ");
            return Task.FromResult(new TerminalCommandResult(output, TerminalCommandEnd.PromptReturned));
        }

        public Task<string> RunAsync(GaiaSessionQuery query, CancellationToken cancellationToken) => Task.FromResult(query.Command switch
        {
            "show cluster state" => ClusterFixture,
            "show uptime" => "fixture uptime",
            "show interfaces all" => "eth0: link up",
            "show route" => "default via 192.0.2.1 dev eth0",
            "netstat -ni" => "Kernel Interface table\nIface MTU RX-OK RX-ERR RX-DRP RX-OVR TX-OK TX-ERR TX-DRP TX-OVR Flg\n" +
                $"eth0 1500 517 0 {Interlocked.Increment(ref nicSamples) * 3} 0 431 0 0 0 BMRU",
            _ => Fixture
        });

        public Task ChangeModeAsync(GaiaShellMode mode, CancellationToken cancellationToken)
        {
            if (mode == GaiaShellMode.Expert)
                ExpertPasswordPending = true;
            else
                Mode = mode;
            TerminalStateChanged?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            IsOpen = false;
            Closed?.Invoke(this, EventArgs.Empty);
        }
    }
}
