using System.IO;
using System.Reflection;

namespace TraceKite.Desktop;

internal sealed class UiPreferences(string directory)
{
    private readonly string path = Path.Combine(directory, "ui-language.txt");

    internal static string Version { get; } = typeof(App).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    internal string Language { get; private set; } = Read(Path.Combine(directory, "ui-language.txt"));

    internal string Pick(string turkish, string english) => Language == "en" ? english : turkish;

    internal void SetLanguage(string language)
    {
        if (language is not ("en" or "tr") || Language == language) return;
        var folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        string temporary = Path.Combine(folder, ".language-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllText(temporary, language);
            File.Move(temporary, path, overwrite: true);
            Language = language;
        }
        finally { File.Delete(temporary); }
    }

    private static string Read(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length != 2) return "tr";
            return stream.ReadByte() == 'e' && stream.ReadByte() == 'n' ? "en" : "tr";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        { return "tr"; }
    }
}
