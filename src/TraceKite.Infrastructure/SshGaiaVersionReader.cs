using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Messages.Transport;
using Renci.SshNet.Security;
using TraceKite.Application;
using TraceKite.Domain;

namespace TraceKite.Infrastructure;

public sealed partial class SshGaiaVersionReader : IGaiaCommandReader
{
    private readonly OpenSshGaiaVersionReader publicKeyReader = new();

    public Task<string> ReadAsync(DeviceProfile profile, CancellationToken cancellationToken, SecureString? password = null,
        ConfirmSshHost? confirmHost = null, GaiaReadOperation operation = GaiaReadOperation.Version)
    {
        profile = profile.Validate();
        if (profile.Authentication == SshAuthentication.PublicKey)
            return publicKeyReader.ReadAsync(profile, cancellationToken, operation: operation);

        return RunPasswordSessionAsync(profile, password, GaiaReadOperations.Command(operation), confirmHost, cancellationToken);
    }

    public async Task VerifyPasswordAsync(DeviceProfile profile, CancellationToken cancellationToken, SecureString? password,
        ConfirmSshHost? confirmHost = null)
    {
        profile = profile.Validate();
        if (profile.Authentication != SshAuthentication.Password)
            throw new InvalidOperationException("The connection test requires password authentication.");

        await RunPasswordSessionAsync(profile, password, null, confirmHost, cancellationToken).ConfigureAwait(false);
    }

    public Task<IGaiaInteractiveSession> OpenPasswordSessionAsync(DeviceProfile profile, CancellationToken cancellationToken,
        SecureString? password, ConfirmSshHost? confirmHost = null)
    {
        profile = profile.Validate();
        if (profile.Authentication != SshAuthentication.Password)
            throw new InvalidOperationException("This interactive session requires password authentication.");

        return Task.Run<IGaiaInteractiveSession>(async () =>
        {
            var client = await ConnectPasswordAsync(profile, password, confirmHost, cancellationToken).ConfigureAwait(false);
            try
            {
                client.KeepAliveInterval = TimeSpan.FromSeconds(25);
                return await GaiaInteractiveSession.OpenAsync(client, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }, cancellationToken);
    }

    public Task<IGaiaInteractiveSession> OpenKeySessionAsync(DeviceProfile profile, SecureString? passphrase, CancellationToken cancellationToken)
    {
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
        return OpenKeySessionAsync(profile, passphrase, directory, cancellationToken);
    }

    internal Task<IGaiaInteractiveSession> OpenKeySessionAsync(DeviceProfile profile, SecureString? passphrase,
        string directory, CancellationToken cancellationToken)
    {
        return Task.Run<IGaiaInteractiveSession>(async () =>
        {
            var client = await AuthenticateKeyAsync(profile, passphrase, directory, static connection => new SshClient(connection),
                cancellationToken).ConfigureAwait(false);
            try
            {
                client.KeepAliveInterval = TimeSpan.FromSeconds(25);
                return await GaiaInteractiveSession.OpenAsync(client, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }, cancellationToken);
    }

    private static async Task<T> AuthenticateKeyAsync<T>(DeviceProfile profile, SecureString? passphrase,
        string directory, Func<ConnectionInfo, T> createClient, CancellationToken cancellationToken) where T : BaseClient
    {
        profile = profile.Validate();
        if (profile.Authentication != SshAuthentication.PublicKey || profile.HostPublicKey.Length == 0)
            throw new GaiaReadException(RunIssue.TrustRequired);

        var keys = new List<PrivateKeyFile>();
        T? client = null;
        bool hostKeyRejected = false;
        try
        {
            foreach (var filename in new[] { "id_ed25519", "id_ecdsa", "id_rsa" })
            {
                string path = Path.Combine(directory, filename);
                if (!File.Exists(path))
                    continue;
                var pointer = passphrase is { Length: > 0 } ? Marshal.SecureStringToBSTR(passphrase) : IntPtr.Zero;
                try
                {
                    keys.Add(pointer == IntPtr.Zero ? new PrivateKeyFile(path) : new PrivateKeyFile(path, Marshal.PtrToStringBSTR(pointer)));
                }
                catch (Exception exception) when (exception is SshException or IOException or UnauthorizedAccessException or
                    CryptographicException or FormatException or NotSupportedException) { }
                finally { if (pointer != IntPtr.Zero) Marshal.ZeroFreeBSTR(pointer); }
            }
            if (keys.Count == 0)
                throw new GaiaReadException(RunIssue.LocalPrivateKeyUnavailable);

            var pinned = profile.HostPublicKey.Split(' ');
            var expectedKey = Convert.FromBase64String(pinned[1]);
            var identities = keys.Select(key => (IPrivateKeySource)new ModernPrivateKey(key)).ToArray();
            using var authentication = new PrivateKeyAuthenticationMethod(profile.Username, identities);
            client = createClient(CreateConnection(profile, pinned[0], authentication));
            client.HostKeyReceived += (_, args) =>
            {
                args.CanTrust = args.Certificate is null && MatchesHostKey(expectedKey, args.HostKey);
                hostKeyRejected |= !args.CanTrust;
            };
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            var connected = client;
            client = null;
            return connected;
        }
        catch (SshException) when (hostKeyRejected) { throw new GaiaReadException(RunIssue.HostKeyRejected); }
        catch (SshOperationTimeoutException) { throw new GaiaReadException(RunIssue.TimedOut); }
        catch (SshAuthenticationException) { throw new GaiaReadException(RunIssue.AuthenticationFailed); }
        catch (Exception exception) when (exception is SshException or IOException or SocketException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new GaiaReadException(RunIssue.ConnectionFailed);
        }
        finally
        {
            client?.Dispose();
            foreach (var key in keys)
                key.Dispose();
        }
    }

    private sealed class ModernPrivateKey(PrivateKeyFile key) : IPrivateKeySource
    {
        public IReadOnlyCollection<HostAlgorithm> HostKeyAlgorithms { get; } = key.HostKeyAlgorithms
            .Where(algorithm => algorithm.Name != "ssh-rsa").ToArray();
    }

    private static async Task<string> RunPasswordSessionAsync(DeviceProfile profile, SecureString? password, string? commandText,
        ConfirmSshHost? confirmHost, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource();
        using var outputLimit = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token, outputLimit.Token);
        try
        {
            using var client = await Task.Run(() => ConnectPasswordAsync(profile, password, confirmHost, cancellationToken),
                cancellationToken).ConfigureAwait(false);
            if (commandText is null)
                return "";
            timeout.CancelAfter(GaiaSshCommand.Budget);
            return await ReadCommandAsync(client.CreateCommand(commandText), outputLimit, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (outputLimit.IsCancellationRequested)
        {
            throw new GaiaReadException(RunIssue.OutputLimit);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested &&
            (timeout.IsCancellationRequested || linked.IsCancellationRequested))
        {
            throw new GaiaReadException(RunIssue.TimedOut);
        }
        catch (SshOperationTimeoutException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new GaiaReadException(RunIssue.TimedOut);
        }
        catch (Exception exception) when (exception is SshException or SocketException or IOException)
        {
            throw new GaiaReadException(RunIssue.ConnectionFailed);
        }
    }

    private static async Task<SshClient> ConnectPasswordAsync(DeviceProfile profile, SecureString? password,
        ConfirmSshHost? confirmHost, CancellationToken cancellationToken)
    {
        if (password is not { Length: > 0 })
            throw new GaiaReadException(RunIssue.PasswordRequired);
        if (profile.HostPublicKey.Length == 0 && confirmHost is null)
            throw new GaiaReadException(RunIssue.TrustRequired);

        if (profile.HostPublicKey.Length == 0)
        {
            var identity = await DiscoverHostAsync(profile, cancellationToken).ConfigureAwait(false);
            if (!await confirmHost!(identity, cancellationToken).ConfigureAwait(false))
                throw new GaiaReadException(RunIssue.HostKeyNotConfirmed);
            cancellationToken.ThrowIfCancellationRequested();
            profile = profile with { HostPublicKey = identity.PublicKey };
        }
        return await AuthenticatePasswordAsync(profile, password, static connection => new SshClient(connection), cancellationToken).ConfigureAwait(false);
    }

    private static async Task<SshHostIdentity> DiscoverHostAsync(DeviceProfile profile, CancellationToken cancellationToken)
    {
        using var discovery = new PasswordAuthenticationMethod(profile.Username, []);
        using var client = new SshClient(CreateConnection(profile, pinnedType: null, discovery));
        SshHostIdentity? observed = null;
        client.HostKeyReceived += (_, args) =>
        {
            args.CanTrust = false;
            if (args.Certificate is not null)
                return;

            var keyType = args.HostKeyName is "rsa-sha2-256" or "rsa-sha2-512" ? "ssh-rsa" : args.HostKeyName;
            var pinned = (profile with { HostPublicKey = keyType + " " + Convert.ToBase64String(args.HostKey) }).Validate();
            observed = new SshHostIdentity(pinned.Host, pinned.Port, pinned.HostPublicKey, pinned.HostKeyFingerprint!);
        };
        try
        {
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SshException) when (observed is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return observed;
        }
        catch (SshOperationTimeoutException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new GaiaReadException(RunIssue.TimedOut);
        }
        catch (SshConnectionException exception) when (exception.DisconnectReason == DisconnectReason.KeyExchangeFailed)
        {
            throw new GaiaReadException(RunIssue.SshNegotiationFailed);
        }
        catch (Exception exception) when (exception is SshException or SocketException or IOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new GaiaReadException(RunIssue.ConnectionFailed);
        }
        throw new GaiaReadException(RunIssue.HostKeyRejected);
    }

    private static async Task<T> AuthenticatePasswordAsync<T>(
        DeviceProfile profile, SecureString password, Func<ConnectionInfo, T> createClient, CancellationToken cancellationToken) where T : BaseClient
    {
        using var timeout = new CancellationTokenSource(GaiaSshCommand.Budget);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, timeout.Token);
        var token = linked.Token;
        bool hostKeyRejected = false;
        var attempt = new SshPasswordAttempt();
        try
        {
            var pinned = profile.HostPublicKey.Split(' ');
            byte[] expectedKey = Convert.FromBase64String(pinned[1]);
            byte[] credential = EncodePassword(password);
            try
            {
                using var authentication = attempt.CreatePasswordMethod(profile.Username, credential);
                using var keyboardInteractive = attempt.CreateInteractiveMethod(profile.Username, credential);
                var client = createClient(CreateConnection(profile, pinned[0], authentication, keyboardInteractive));
                client.HostKeyReceived += (_, args) =>
                {
                    args.CanTrust = args.Certificate is null && MatchesHostKey(expectedKey, args.HostKey);
                    hostKeyRejected |= !args.CanTrust;
                };

                try
                {
                    await client.ConnectAsync(token).ConfigureAwait(false);
                    return client;
                }
                catch
                {
                    client.Dispose();
                    throw;
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(credential);
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new GaiaReadException(RunIssue.TimedOut);
        }
        catch (SshException) when (hostKeyRejected)
        {
            throw new GaiaReadException(RunIssue.HostKeyRejected);
        }
        catch (SshConnectionException exception) when (exception.DisconnectReason == DisconnectReason.KeyExchangeFailed)
        {
            throw new GaiaReadException(RunIssue.SshNegotiationFailed);
        }
        catch (SshAuthenticationException)
        {
            throw new GaiaReadException(attempt.Issue);
        }
        catch (SshOperationTimeoutException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new GaiaReadException(RunIssue.TimedOut);
        }
        catch (Exception exception) when (exception is SshException or SocketException or IOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (timeout.IsCancellationRequested)
                throw new GaiaReadException(RunIssue.TimedOut);
            throw new GaiaReadException(RunIssue.ConnectionFailed);
        }
    }

    private static async Task<string> ReadCommandAsync(
        SshCommand command, CancellationTokenSource outputLimit, CancellationToken cancellationToken)
    {
        var stdout = GaiaSshCommand.ReadBoundedAsync(command.OutputStream, outputLimit, cancellationToken);
        var stderr = GaiaSshCommand.ReadBoundedAsync(command.ExtendedOutputStream, outputLimit, cancellationToken);
        try
        {
            await command.ExecuteAsync(cancellationToken).ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (command.ExitStatus != 0)
                throw new GaiaReadException(RunIssue.CommandRejected);
            return await stdout.ConfigureAwait(false);
        }
        finally
        {
            command.Dispose();
            try { await Task.WhenAll(stdout, stderr).ConfigureAwait(false); }
            catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException) { }
        }
    }

    internal static bool AcceptsHostKeyAlgorithm(string pinnedType, string offeredAlgorithm) =>
        pinnedType == "ssh-rsa" ? offeredAlgorithm is "rsa-sha2-256" or "rsa-sha2-512" : pinnedType == offeredAlgorithm;

    private static ConnectionInfo CreateConnection(DeviceProfile profile, string? pinnedType, params AuthenticationMethod[] methods)
    {
        var connection = new ConnectionInfo(profile.Host, profile.Port, profile.Username, methods)
        {
            Timeout = TimeSpan.FromSeconds(GaiaSshCommand.ConnectTimeoutSeconds)
        };
        foreach (var algorithm in connection.HostKeyAlgorithms.Keys.ToArray())
        {
            bool allowed = pinnedType is null
                ? algorithm is "ssh-ed25519" or "ecdsa-sha2-nistp256" or "ecdsa-sha2-nistp384" or
                    "ecdsa-sha2-nistp521" or "rsa-sha2-256" or "rsa-sha2-512"
                : AcceptsHostKeyAlgorithm(pinnedType, algorithm);
            if (!allowed)
                connection.HostKeyAlgorithms.Remove(algorithm);
        }
        return connection;
    }

    internal static bool MatchesHostKey(ReadOnlySpan<byte> expected, ReadOnlySpan<byte> presented) =>
        CryptographicOperations.FixedTimeEquals(expected, presented);

    internal static byte[] EncodePassword(SecureString password)
    {
        var characters = new char[password.Length];
        var pointer = Marshal.SecureStringToGlobalAllocUnicode(password);
        try
        {
            Marshal.Copy(pointer, characters, 0, characters.Length);
            return Encoding.UTF8.GetBytes(characters);
        }
        finally
        {
            Array.Clear(characters);
            Marshal.ZeroFreeGlobalAllocUnicode(pointer);
        }
    }
}
