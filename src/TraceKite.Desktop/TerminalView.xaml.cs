using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using TraceKite.Application;

namespace TraceKite.Desktop;

public partial class TerminalView : UserControl
{
    private const string AssetHost = "tracekite-workbench.invalid";
    private const string Page = "https://" + AssetHost + "/index.html";
    private readonly StringBuilder buffer = new();
    private bool initializing;
    private bool disposed;
    private bool ready;
    private bool acceptingInput;
    private bool passwordEntry;
    private bool copyRequested;
    private bool usingFallback;
    private int columns = 100;
    private int rows = 30;

    public TerminalView() => InitializeComponent();

    public event EventHandler<string>? InputReceived;
    public event EventHandler<(int Columns, int Rows)>? SizeReceived;
    public event EventHandler<string>? StatusChanged;
    internal string? CacheDirectory { get; set; }
    internal bool IsReady => ready;

    private async void OnLoaded(object sender, RoutedEventArgs args) => await InitializeAsync();
    private async void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args) => await InitializeAsync();

    private async Task InitializeAsync()
    {
        if (!IsLoaded || !IsVisible || initializing || disposed)
            return;
        initializing = true;
        _ = CheckStartupAsync();
        try
        {
            var cache = CacheDirectory ?? Path.Combine(App.WorkspaceDirectory, "TerminalCache");
            Directory.CreateDirectory(cache);
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: cache);
            if (disposed || usingFallback) return;
            await Surface.EnsureCoreWebView2Async(environment);
            if (disposed || usingFallback) return;
            var core = Surface.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.NavigationStarting += (_, e) => e.Cancel = !string.Equals(e.Uri, Page, StringComparison.Ordinal);
            core.SetVirtualHostNameToFolderMapping(AssetHost, Path.Combine(AppContext.BaseDirectory, "TerminalAssets"),
                CoreWebView2HostResourceAccessKind.Deny);
            core.NavigationCompleted += (_, e) =>
            {
                if (!e.IsSuccess)
                    OpenFallback();
            };
            core.ProcessFailed += (_, _) => OpenFallback();
            core.WebMessageReceived += OnWebMessage;
            core.Navigate(Page);
        }
        catch (Exception exception) when (exception is WebView2RuntimeNotFoundException or COMException or IOException or
            UnauthorizedAccessException or InvalidOperationException)
        {
            if (!disposed)
                OpenFallback();
        }
    }

    private async Task CheckStartupAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(12));
        if (!disposed && !ready && !usingFallback)
            OpenFallback();
    }

    private void OpenFallback()
    {
        if (disposed || usingFallback) return;
        usingFallback = true;
        ready = false;
        Surface.Visibility = Visibility.Hidden;
        SurfaceMessage.Visibility = Visibility.Collapsed;
        Fallback.Visibility = Visibility.Visible;
        FallbackInput.IsEnabled = acceptingInput;
        FallbackPassword.IsEnabled = acceptingInput;
        AppendFallback(buffer.ToString());
        buffer.Clear();
        FocusTerminal();
        StatusChanged?.Invoke(this, "VT ekranı yüklenemedi. CLI satır modunda açık.");
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (disposed || usingFallback || !string.Equals(args.Source, Page, StringComparison.Ordinal) || args.WebMessageAsJson.Length > 1_700_000)
            return;
        using var message = JsonDocument.Parse(args.WebMessageAsJson);
        var data = message.RootElement;
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String)
            return;
        switch (type.GetString())
        {
            case "ready":
                ready = true;
                Surface.Visibility = Visibility.Visible;
                Post("enabled", acceptingInput);
                Post("password", passwordEntry);
                if (buffer.Length > 0)
                {
                    Post("write", buffer.ToString());
                    buffer.Clear();
                }
                PublishSize(data);
                if (acceptingInput && IsVisible)
                    FocusTerminal();
                break;
            case "size":
                PublishSize(data);
                break;
            case "input" when acceptingInput && IsVisible:
                if (GetValue(data) is { Length: > 0 and <= 65536 } input)
                    InputReceived?.Invoke(this, input);
                break;
            case "copy-key":
                CopyOutput();
                break;
            case "paste-key" when acceptingInput && IsVisible:
                try
                {
                    if (Clipboard.GetText() is { Length: > 0 and <= 65536 } pasted && !pasted.Any(char.IsControl))
                    {
                        if (passwordEntry) InputReceived?.Invoke(this, pasted);
                        else Post("paste", pasted);
                    }
                    else
                        StatusChanged?.Invoke(this, "Panodan tek satır yapıştırılabilir. Çok satırlı metni satır satır gözden geçirin.");
                }
                catch (ExternalException) { StatusChanged?.Invoke(this, "Pano kullanılamadı."); }
                break;
            case "copy" when copyRequested:
                copyRequested = false;
                if (GetValue(data) is { Length: > 0 and <= 262144 } output)
                {
                    try { Clipboard.SetText(output); StatusChanged?.Invoke(this, "Terminal çıktısı kopyalandı."); }
                    catch (ExternalException) { StatusChanged?.Invoke(this, "Pano kullanılamadı."); }
                }
                break;
        }
    }

    private static string? GetValue(JsonElement data) =>
        data.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private void PublishSize(JsonElement data)
    {
        if (data.TryGetProperty("cols", out var width) && width.TryGetInt32(out var nextColumns) && nextColumns is >= 10 and <= 500 &&
            data.TryGetProperty("rows", out var height) && height.TryGetInt32(out var nextRows) && nextRows is >= 3 and <= 250)
        {
            columns = nextColumns;
            rows = nextRows;
            SizeReceived?.Invoke(this, (columns, rows));
        }
    }

    public void SetInputEnabled(bool value)
    {
        acceptingInput = value;
        FallbackInput.IsEnabled = value;
        FallbackPassword.IsEnabled = value;
        Post("enabled", value);
    }

    public void SetPasswordEntry(bool value)
    {
        if (passwordEntry == value) return;
        passwordEntry = value;
        FallbackPassword.Clear();
        FallbackPassword.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        FallbackInput.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
        Post("password", value);
        if (usingFallback)
            FocusTerminal();
    }

    public void Reset(string initialOutput)
    {
        buffer.Clear();
        FallbackOutput.Clear();
        FallbackInput.Clear();
        FallbackPassword.Clear();
        Post("reset");
        Write(initialOutput);
        SizeReceived?.Invoke(this, (columns, rows));
    }

    public void Write(string text)
    {
        if (usingFallback)
        {
            AppendFallback(text);
            return;
        }
        if (ready)
        {
            Post("write", text);
            return;
        }
        buffer.Append(text);
        if (buffer.Length > 262144)
            buffer.Remove(0, buffer.Length - 262144);
    }

    public void FocusTerminal()
    {
        if (usingFallback && IsVisible)
        {
            if (passwordEntry) FallbackPassword.Focus();
            else FallbackInput.Focus();
        }
        else if (ready && IsVisible)
        {
            Surface.Focus();
            Post("focus");
        }
    }

    public void CopyOutput()
    {
        if (usingFallback)
        {
            var output = FallbackOutput.SelectionLength == 0 ? FallbackOutput.Text : FallbackOutput.SelectedText;
            if (output.Length == 0) return;
            try { Clipboard.SetText(output); StatusChanged?.Invoke(this, "Terminal çıktısı kopyalandı."); }
            catch (ExternalException) { StatusChanged?.Invoke(this, "Pano kullanılamadı."); }
            return;
        }
        if (!ready) return;
        copyRequested = true;
        Post("copy");
    }

    public void ClearOutput()
    {
        FallbackOutput.Clear();
        Post("clear");
    }

    private void AppendFallback(string value)
    {
        var content = FallbackOutput.Text + TroubleshootingCatalog.CleanOutput(value);
        FallbackOutput.Text = content.Length > 262144 ? content[^262144..] : content;
        FallbackOutput.ScrollToEnd();
    }

    private void OnFallbackKeyDown(object sender, KeyEventArgs args)
    {
        if (!acceptingInput) return;
        if (args.Key == Key.Enter)
        {
            args.Handled = true;
            string line = FallbackInput.Text;
            FallbackInput.Clear();
            if (!line.Any(char.IsControl))
                InputReceived?.Invoke(this, line + "\r");
        }
        else if (args.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && FallbackInput.SelectionLength == 0)
        {
            args.Handled = true;
            FallbackInput.Clear();
            InputReceived?.Invoke(this, "\u0003");
        }
    }

    private void OnFallbackPasswordKeyDown(object sender, KeyEventArgs args)
    {
        if (!acceptingInput || !passwordEntry) return;
        if (args.Key == Key.Enter)
        {
            args.Handled = true;
            using var credential = FallbackPassword.SecurePassword;
            FallbackPassword.Clear();
            var pointer = Marshal.SecureStringToBSTR(credential);
            try
            {
                var input = Marshal.PtrToStringBSTR(pointer);
                if (!input.Any(char.IsControl))
                    InputReceived?.Invoke(this, input + "\r");
            }
            finally { Marshal.ZeroFreeBSTR(pointer); }
        }
        else if (args.Key == Key.Escape || args.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
        {
            args.Handled = true;
            FallbackPassword.Clear();
            InputReceived?.Invoke(this, "\u0003");
        }
    }

    public void CloseSurface()
    {
        disposed = true;
        buffer.Clear();
        FallbackPassword.Clear();
        Surface.Dispose();
    }

    private void Post(string type, object? value = null)
    {
        if (ready && !disposed)
            Surface.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { type, value }));
    }
}
