using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace TraceKite.Domain;

public enum SshAuthentication
{
    PublicKey,
    Password
}

public sealed partial record DeviceProfile(
    Guid Id,
    string Name,
    string Host,
    int Port,
    string Username,
    string HostPublicKey,
    SshAuthentication Authentication = SshAuthentication.PublicKey)
{
    public static DeviceProfile Create(
        Guid id, string? name, string? host, int port, string? username, string? hostPublicKey,
        SshAuthentication authentication = SshAuthentication.PublicKey)
    {
        name = name?.Trim() ?? "";
        host = host?.Trim() ?? "";
        username = username?.Trim() ?? "";

        if (id == Guid.Empty)
            throw new ArgumentException("Profil kimliği geçersiz.");
        if (name.Length is 0 or > 64 || name.Any(char.IsControl))
            throw new ArgumentException("Profil adı 1–64 karakter olmalıdır.");
        if (port is < 1 or > 65535)
            throw new ArgumentException("SSH portu 1–65535 arasında olmalıdır.");
        if (!UsernamePattern().IsMatch(username))
            throw new ArgumentException("SSH kullanıcı adında harf, rakam, nokta, tire veya alt çizgi kullanın.");
        if (authentication is not (SshAuthentication.PublicKey or SshAuthentication.Password))
            throw new ArgumentException("SSH kimlik doğrulama yöntemi geçersiz.");

        return new DeviceProfile(id, name, NormalizeHost(host), port, username, NormalizeKey(hostPublicKey), authentication);
    }

    public DeviceProfile Validate() => Create(Id, Name, Host, Port, Username, HostPublicKey, Authentication);

    public string? HostKeyFingerprint => HostPublicKey.Length == 0
        ? null
        : "SHA256:" + Convert.ToBase64String(SHA256.HashData(
            Convert.FromBase64String(HostPublicKey.Split(' ')[1]))).TrimEnd('=');

    private static string NormalizeHost(string host)
    {
        if (host.Length is 0 or > 253 || host.Contains('%'))
            throw new ArgumentException("Geçerli bir cihaz adı, IPv4 veya IPv6 adresi girin.");

        if (IPAddress.TryParse(host, out var address))
        {
            if (address.AddressFamily == AddressFamily.InterNetwork && host != address.ToString())
                throw new ArgumentException("IPv4 adresini dört ondalık bölümle yazın.");
            return address.ToString();
        }

        if (!DnsNamePattern().IsMatch(host) || host.All(c => char.IsAsciiDigit(c) || c == '.'))
            throw new ArgumentException("Geçerli bir cihaz adı, IPv4 veya IPv6 adresi girin.");

        return host.ToLowerInvariant();
    }

    private static string NormalizeKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return "";
        if (key.Length > 8192 || key.Any(c => char.IsControl(c) && c != '\t'))
            throw new ArgumentException("SSH sunucu açık anahtarı tek satır olmalıdır.");

        var parts = key.Trim().Split([' ', '\t'], 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts[0] is not ("ssh-ed25519" or "ecdsa-sha2-nistp256"
            or "ecdsa-sha2-nistp384" or "ecdsa-sha2-nistp521" or "ssh-rsa"))
            throw new ArgumentException("OpenSSH biçiminde bir Ed25519, ECDSA veya RSA sunucu açık anahtarı girin.");

        Span<byte> decoded = new byte[6144];
        if (!Convert.TryFromBase64String(parts[1], decoded, out int length) || length < 8)
            throw new ArgumentException("SSH sunucu açık anahtarı okunamadı.");

        var algorithmLength = BinaryPrimitives.ReadUInt32BigEndian(decoded);
        if (algorithmLength != parts[0].Length || length <= 4 + algorithmLength ||
            Encoding.ASCII.GetString(decoded.Slice(4, (int)algorithmLength)) != parts[0])
            throw new ArgumentException("SSH anahtar türü, açık anahtarın içeriğiyle uyuşmuyor.");

        return parts[0] + " " + Convert.ToBase64String(decoded[..length]);
    }

    [GeneratedRegex(@"\A[A-Za-z0-9_][A-Za-z0-9_.-]{0,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex UsernamePattern();

    [GeneratedRegex(@"\A[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?)*\.?\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex DnsNamePattern();
}
