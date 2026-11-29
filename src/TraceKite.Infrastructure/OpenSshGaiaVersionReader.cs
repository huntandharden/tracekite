using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security;
using TraceKite.Application;
using TraceKite.Domain;

namespace TraceKite.Infrastructure;

public sealed class OpenSshGaiaVersionReader
{
    public async Task<string> ReadAsync(DeviceProfile profile, CancellationToken cancellationToken, SecureString? password = null,
        ConfirmSshHost? confirmHost = null, GaiaReadOperation operation = GaiaReadOperation.Version)
    {
        profile = profile.Validate();
        if (profile.HostPublicKey.Length == 0)
            throw new GaiaReadException(RunIssue.TrustRequired);
        if (profile.Authentication != SshAuthentication.PublicKey || password is not null)
            throw new InvalidOperationException("This transport only supports OpenSSH public-key authentication.");

        string executable = Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe");
        if (!File.Exists(executable))
            throw new GaiaReadException(RunIssue.OpenSshUnavailable);

        string alias = "tracekite-" + profile.Id.ToString("N");
        var folder = Directory.CreateTempSubdirectory("tracekite-ssh-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "known_hosts"),
                alias + " " + profile.HostPublicKey + "\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "ssh_config"), "", cancellationToken);
            return await RunAsync(CreateStartInfo(executable, folder.FullName, alias, profile, operation),
                GaiaSshCommand.Budget, cancellationToken);
        }
        catch (IOException)
        {
            throw new GaiaReadException(RunIssue.ConnectionFailed);
        }
        catch (UnauthorizedAccessException)
        {
            throw new GaiaReadException(RunIssue.ConnectionFailed);
        }
        finally
        {
            TryDelete(Path.Combine(folder.FullName, "known_hosts"));
            TryDelete(Path.Combine(folder.FullName, "ssh_config"));
            try { folder.Delete(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static ProcessStartInfo CreateStartInfo(
        string executable, string directory, string alias, DeviceProfile profile,
        GaiaReadOperation operation = GaiaReadOperation.Version)
    {
        var info = new ProcessStartInfo(executable)
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        string[] arguments =
        [
            "-F", "ssh_config", "-T", "-n",
            "-o", "BatchMode=yes",
            "-o", "PreferredAuthentications=publickey",
            "-o", "IdentitiesOnly=yes",
            "-o", "StrictHostKeyChecking=yes",
            "-o", "UserKnownHostsFile=known_hosts",
            "-o", "GlobalKnownHostsFile=none",
            "-o", "UpdateHostKeys=no",
            "-o", "HostKeyAlias=" + alias,
            "-o", "ClearAllForwardings=yes",
            "-o", "ForwardAgent=no",
            "-o", "PermitLocalCommand=no",
            "-o", "ConnectTimeout=" + GaiaSshCommand.ConnectTimeoutSeconds.ToString(CultureInfo.InvariantCulture),
            "-o", "ConnectionAttempts=1",
            "-o", "LogLevel=ERROR",
            "-p", profile.Port.ToString(CultureInfo.InvariantCulture),
            "-l", profile.Username, "--", profile.Host, GaiaReadOperations.Command(operation)
        ];
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        return info;
    }

    internal static async Task<string> RunAsync(
        ProcessStartInfo info, TimeSpan budget, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Process process;
        try
        {
            process = Process.Start(info) ?? throw new GaiaReadException(RunIssue.OpenSshUnavailable);
        }
        catch (Win32Exception)
        {
            throw new GaiaReadException(RunIssue.OpenSshUnavailable);
        }

        using (process)
        using (var timeout = new CancellationTokenSource(budget))
        using (var outputLimit = new CancellationTokenSource())
        using (var cancel = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, timeout.Token, outputLimit.Token))
        {
            var stdout = GaiaSshCommand.ReadBoundedAsync(process.StandardOutput.BaseStream, outputLimit, cancel.Token);
            var stderr = GaiaSshCommand.ReadBoundedAsync(process.StandardError.BaseStream, outputLimit, cancel.Token);
            try
            {
                await process.WaitForExitAsync(cancel.Token);
                var output = await stdout;
                var error = await stderr;
                if (process.ExitCode != 0)
                    throw new GaiaReadException(ClassifyFailure(process.ExitCode, error));
                return output;
            }
            catch (OperationCanceledException) when (outputLimit.IsCancellationRequested)
            {
                throw new GaiaReadException(RunIssue.OutputLimit);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested &&
                !cancellationToken.IsCancellationRequested)
            {
                throw new GaiaReadException(RunIssue.TimedOut);
            }
            finally
            {
                if (!process.HasExited)
                {
                    try { process.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) { }
                    catch (Win32Exception) { }
                }
                try { await Task.WhenAll(stdout, stderr).WaitAsync(TimeSpan.FromSeconds(2)); }
                catch (OperationCanceledException) { }
                catch (TimeoutException) { }
                catch (IOException) { }
            }
        }
    }

    private static RunIssue ClassifyFailure(int exitCode, string error)
    {
        if (error.Contains("host key verification failed", StringComparison.OrdinalIgnoreCase) ||
            error.Contains("host identification has changed", StringComparison.OrdinalIgnoreCase) ||
            error.Contains("no matching host key type", StringComparison.OrdinalIgnoreCase))
            return RunIssue.HostKeyRejected;
        if (error.Contains("permission denied", StringComparison.OrdinalIgnoreCase))
            return RunIssue.AuthenticationFailed;
        if (error.Contains("connection timed out", StringComparison.OrdinalIgnoreCase))
            return RunIssue.TimedOut;
        return exitCode == 255 ? RunIssue.ConnectionFailed : RunIssue.CommandRejected;
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
