using System.IO;
using System.Windows;
using TraceKite.Application;
using TraceKite.Infrastructure;

namespace TraceKite.Desktop;

public partial class App : System.Windows.Application
{
    internal static string WorkspaceDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TraceKite");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.FirstOrDefault() == "--migrate-preview")
        {
            int status = 0;
            try
            {
                if (e.Args is not [_, var folder, var package, var checksum])
                    throw new ArgumentException("Usage: TraceKite.exe --migrate-preview <preview folder> <Windows ZIP> <SHA-256 file>");
                PortableUpdates.MigratePreview(folder, package, checksum);
            }
            catch (Exception exception) when (exception is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException)
            {
                status = 1;
                MessageBox.Show(exception.Message, "TraceKite · Preview migration", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            Shutdown(status);
            return;
        }
        var updates = new PortableUpdates(AppContext.BaseDirectory);
        if (!e.Args.Contains("--skip-update", StringComparer.Ordinal) && updates.Redirect() is { } replacement)
        {
            try
            {
                PortableUpdates.Start(replacement);
                Shutdown();
                return;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                MessageBox.Show("Güncel paket açılamadı. Temel kurulum başlatılıyor.", "TraceKite · Güncellemeler");
            }
        }
        var store = new JsonWorkspaceStore(WorkspaceDirectory);
        var reader = new SshGaiaVersionReader();
        var viewModel = new WorkspaceViewModel(store, new ReadGaiaVersion(reader, store), reader, reader);
        var window = new WorkbenchWindow(viewModel);
        window.CompatibilityRequested += (_, _) =>
        {
            var fallback = new MainWindow(viewModel);
            viewModel.ShowStatus("WebView2 açılamadı. TraceKite uyumluluk modunda çalışıyor.");
            MainWindow = fallback;
            fallback.Show();
            window.Close();
        };
        MainWindow = window;
        window.Show();
    }
}
