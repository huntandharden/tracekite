using System.IO;
using System.Text;
using TraceKite.Application;

namespace TraceKite.Desktop;

internal static class TerminalTextExport
{
    public static async Task WriteAsync(string path, string output)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        string temporary = Path.Combine(directory, $".TraceKite-{Guid.NewGuid():N}.tmp");
        try
        {
            string text = TroubleshootingCatalog.CleanOutput(output).ReplaceLineEndings("\r\n");
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 4096, useAsync: true))
            await using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)))
            {
                await writer.WriteAsync(text);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
    }
}
