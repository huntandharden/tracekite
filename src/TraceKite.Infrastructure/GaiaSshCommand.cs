using System.Text;

namespace TraceKite.Infrastructure;

internal static class GaiaSshCommand
{
    public const int ConnectTimeoutSeconds = 8;
    public static readonly TimeSpan Budget = TimeSpan.FromSeconds(20);
    private const int MaxOutputBytes = 65536;

    public static async Task<string> ReadBoundedAsync(
        Stream stream, CancellationTokenSource limit, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        using var data = new MemoryStream();
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (data.Length + read > MaxOutputBytes)
            {
                await limit.CancelAsync().ConfigureAwait(false);
                throw new OperationCanceledException(limit.Token);
            }
            data.Write(buffer.AsSpan(0, read));
        }
        return Encoding.UTF8.GetString(data.GetBuffer().AsSpan(0, (int)data.Length));
    }
}
