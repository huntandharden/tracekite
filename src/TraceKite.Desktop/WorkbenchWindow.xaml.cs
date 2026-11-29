using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using TraceKite.Application;
using TraceKite.Domain;

namespace TraceKite.Desktop;

public partial class WorkbenchWindow : Window
{
    private const string Origin = "https://tracekite-console.invalid";
    private const string Page = Origin + "/workbench.html";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> AssetPaths = new(StringComparer.Ordinal)
    {
        "/workbench.html", "/workbench.css", "/workbench.js", "/workbench-triage.js", "/workbench-terminal.js", "/brand.png",
        "/workbench-language.js", "/workbench-triage-en.js",
        "/vendor/xterm.js", "/vendor/xterm.css", "/vendor/addon-fit.js"
    };
    private readonly WorkspaceViewModel workspace;
    private readonly WorkbenchTools work;
    private readonly string cache;
    private readonly string guidePath;
    private readonly UiPreferences preferences;
    private readonly PortableUpdates updates = new(AppContext.BaseDirectory);
    private CommunityGuides? guides;
    private bool updating;
    private string updateNotice = "";
    private string? updateFile;
    private bool ready;
    private bool initialized;
    private bool disposed;
    private bool statePending;
    private bool closePending;
    private bool compatibility;

    public WorkbenchWindow(WorkspaceViewModel workspace) : this(workspace, App.WorkspaceDirectory) { }

    internal WorkbenchWindow(WorkspaceViewModel workspace, string dataDirectory)
    {
        this.workspace = workspace;
        preferences = new UiPreferences(dataDirectory);
        cache = Path.Combine(dataDirectory, "WorkbenchCache");
        guidePath = Path.Combine(dataDirectory, "guide-cases.json");
        InitializeComponent();
        ApplyWindowLanguage();
        work = new WorkbenchTools(this, workspace, dataDirectory, preferences, Send);
        Loaded += OnLoaded;
        workspace.PropertyChanged += OnWorkspaceChanged;
        workspace.TerminalOutput += OnTerminalOutput;
        workspace.TerminalOpened += OnTerminalOpened;
    }

    public event EventHandler? CompatibilityRequested;
    internal bool IsReady => ready;

    private void ApplyWindowLanguage()
    {
        string Pick(string turkish, string english) => preferences.Pick(turkish, english);
        System.Windows.Automation.AutomationProperties.SetName(MinimizeControl, Pick("Simge durumuna küçült", "Minimize"));
        System.Windows.Automation.AutomationProperties.SetName(MaximizeControl, Pick("Pencereyi büyüt veya geri yükle", "Maximize or restore"));
        System.Windows.Automation.AutomationProperties.SetName(CloseControl, Pick("Pencereyi kapat", "Close window"));
        StartupMessage.Text = Pick("TraceKite açılıyor…", "Opening TraceKite…");
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        _ = CheckStartupAsync();
        try
        {
            Directory.CreateDirectory(cache);
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: cache);
            if (disposed || compatibility) return;
            await Renderer.EnsureCoreWebView2Async(environment);
            if (disposed || compatibility) return;
            var core = Renderer.CoreWebView2;
            var settings = core.Settings;
            settings.AreHostObjectsAllowed = false;
            settings.AreDevToolsEnabled = false;
            settings.AreDefaultContextMenusEnabled = false;
            settings.AreBrowserAcceleratorKeysEnabled = false;
            settings.IsStatusBarEnabled = false;
            settings.IsPasswordAutosaveEnabled = false;
            settings.IsGeneralAutofillEnabled = false;
            settings.AreDefaultScriptDialogsEnabled = false;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.FrameNavigationStarting += (_, args) => args.Cancel = true;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.DownloadStarting += (_, args) => args.Cancel = true;
            core.NavigationStarting += (_, args) => args.Cancel = args.Uri != Page || initialized;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
                CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += (_, args) =>
            {
                if (!Uri.TryCreate(args.Request.Uri, UriKind.Absolute, out var location) ||
                    location.GetLeftPart(UriPartial.Authority) != Origin || location.Query.Length != 0 ||
                    !AssetPaths.Contains(location.AbsolutePath) || args.Request.Method != "GET")
                    args.Response = environment.CreateWebResourceResponse(null, 403, "Forbidden", "");
            };
            core.SetVirtualHostNameToFolderMapping(new Uri(Origin).Host, Path.Combine(AppContext.BaseDirectory, "TerminalAssets"),
                CoreWebView2HostResourceAccessKind.Deny);
            core.WebMessageReceived += OnRequest;
            core.NavigationCompleted += (_, args) => { if (!args.IsSuccess && !initialized) OpenCompatibility(); };
            core.ProcessFailed += (_, args) => OnProcessFailure(args.ProcessFailedKind);
            core.Navigate(Page);
        }
        catch (Exception exception) when (exception is WebView2RuntimeNotFoundException or COMException or IOException or
            UnauthorizedAccessException or InvalidOperationException)
        {
            OpenCompatibility();
        }
    }

    private async Task CheckStartupAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(15));
        if (!initialized) OpenCompatibility();
    }

    private void OnProcessFailure(CoreWebView2ProcessFailedKind kind)
    {
        if (kind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited))
            return;
        if (!initialized) { OpenCompatibility(); return; }
        ready = false;
        Renderer.Visibility = Visibility.Hidden;
        StartupMessage.Text = preferences.Pick("Arayüz işlemi kapandı. TraceKite’ı yeniden açın.", "The interface closed. Reopen TraceKite.");
        StartupMessage.Visibility = Visibility.Visible;
    }

    private void OpenCompatibility()
    {
        if (disposed || initialized || compatibility) return;
        compatibility = true;
        if (CompatibilityRequested is { } handler)
            handler(this, EventArgs.Empty);
        else
            StartupMessage.Text = preferences.Pick("Yeni çalışma alanı için Microsoft Edge WebView2 gerekiyor.", "The workspace requires Microsoft Edge WebView2.");
    }

    private async void OnRequest(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (disposed || compatibility || args.Source != Page || !WorkbenchRequest.TryParse(args.WebMessageAsJson, out var request))
            return;
        try
        {
            if (request.Op == "ready")
            {
                if (initialized) return;
                initialized = true;
                ready = true;
                Renderer.Visibility = Visibility.Visible;
                StartupMessage.Visibility = Visibility.Collapsed;
                await workspace.LoadAsync();
                Send("catalog", new
                {
                    topics = workspace.CatalogTopics,
                    workflows = TriageWorkflow.All,
                    entries = TroubleshootingCatalog.Entries.Select(row => new
                    {
                        row.Id, row.Category, row.Title, row.Command, row.Mode, row.Purpose,
                        shell = row.ShellMode?.ToString(), run = row.Query is not null, runWithoutSession = row.Operation is not null,
                        prepare = row.HasUsableCommand, related = row.Performance?.RelatedCommands,
                        manual = row.Performance?.Use == PerformanceUse.Manual,
                        source = row.Source is not null
                    })
                });
                Send("language", preferences.Language);
                Send("version", UiPreferences.Version);
                guides = CommunityGuides.Load(guidePath, out bool invalidPack);
                Send("community", guides);
                if (invalidPack) updateNotice = "Yerel rehber dosyası okunamadı. Uygulamayla gelen vakalar kullanılıyor.";
                SendUpdateState();
                SendEditor();
                SendState();
                return;
            }
            if (ready)
                await DispatchAsync(request);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or FormatException)
        {
            workspace.ShowStatus(exception.Message);
        }
        catch (GaiaReadException exception) { workspace.ShowStatus(RunRow.IssueDetail(exception.Issue)); }
        catch (OperationCanceledException) { workspace.ShowStatus("İşlem iptal edildi."); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or Win32Exception or ExternalException)
        {
            workspace.ShowStatus("İşlem tamamlanamadı. Dosyayı ve erişim izinlerini kontrol edin.");
        }
        finally
        {
            if (closePending && !workspace.IsBusy && !work.IsBusy && !updating && !disposed)
                _ = Dispatcher.BeginInvoke(Close);
        }
    }

    private async Task DispatchAsync(WorkbenchRequest request)
    {
        switch (request.Op)
        {
            case "language.set":
                try
                {
                    preferences.SetLanguage(request.Text("language", 2));
                    ApplyWindowLanguage();
                    Send("language", preferences.Language);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    Send("language", preferences.Language);
                    workspace.ShowStatus(preferences.Pick("Dil seçimi kaydedilemedi.", "The language preference could not be saved."));
                }
                break;
            case "profile.select" when workspace.CanEditProfile:
                if (Guid.TryParse(request.Text("id", 36), out var id) && workspace.Profiles.FirstOrDefault(p => p.Id == id) is { } profile)
                { workspace.SelectedProfile = profile; SendEditor(); }
                break;
            case "profile.new" when workspace.CanEditProfile:
                workspace.NewProfile();
                SendEditor();
                break;
            case "profile.save" when workspace.CanEditProfile:
                workspace.ProfileName = request.Text("name", 64);
                workspace.Host = request.Text("host", 253);
                workspace.Port = request.Text("port", 5);
                workspace.Username = request.Text("username", 64);
                workspace.HostPublicKey = request.Text("publicKey", 8192);
                workspace.Authentication = request.Text("auth", 12) switch
                {
                    "Password" => SshAuthentication.Password, "PublicKey" => SshAuthentication.PublicKey,
                    _ => throw new ArgumentException("Geçerli kimlik doğrulama yöntemini seçin.")
                };
                await workspace.SaveProfileAsync();
                SendEditor();
                break;
            case "session.connect" when workspace.CanConnect && !updating:
                using (var secret = request.Secret("secret", 1024))
                    await workspace.ConnectAsync(secret, ConfirmHostAsync);
                SendEditor();
                break;
            case "session.disconnect" when workspace.CanDisconnect:
                work.CancelTransfer();
                workspace.Disconnect();
                break;
            case "session.cancel": workspace.CancelQuery(); break;
            case "terminal.input" when workspace.CanSendTerminalInput:
                await workspace.SendTerminalInputAsync(request.Text("text", 65536));
                break;
            case "terminal.resize":
                if (request.Integer("cols") is >= 10 and <= 500 and var cols && request.Integer("rows") is >= 3 and <= 250 and var rows)
                    await workspace.ResizeTerminalAsync(cols, rows);
                break;
            case "terminal.expert": await workspace.ChangeShellAsync(GaiaShellMode.Expert); break;
            case "terminal.clish": await workspace.ChangeShellAsync(GaiaShellMode.Clish); break;
            case "terminal.save": await SaveAsync("oturum", workspace.TerminalExportText()); break;
            case "terminal.review": PrepareReview(workspace.TerminalExportText(), "Terminal oturumunun son bölümü", true); break;
            case "terminal.run" when workspace.CanRunTransferredCommand:
                string command = request.Text("text", 65535);
                string entryId = request.Text("id", 150);
                var entry = FindCommand(entryId);
                if (entryId.Length != 0 && entry?.HasUsableCommand != true) break;
                if (entry?.Performance?.Use == PerformanceUse.Manual && HasCommandPlaceholders(command))
                { workspace.ShowStatus("Komut taslağındaki yer tutucuları doldur."); break; }
                if (entry?.ShellMode is { } mode && (mode == GaiaShellMode.Expert) != workspace.InExpert)
                { workspace.ShowStatus($"Bu komut {mode} kabuğunu gerektiriyor."); break; }
                if (!string.IsNullOrWhiteSpace(command) && !command.Any(char.IsControl) &&
                    await workspace.RunTransferredCommandAsync(command) && workspace.LastTerminalCommandRun is { } latest)
                    Send("stagedDone", RecordId(latest));
                break;
            case "clipboard.copy":
                string text = request.Text("text", 262144);
                if (!string.IsNullOrEmpty(text)) { Clipboard.SetText(text); workspace.ShowStatus("Metin kopyalandı."); }
                break;
            case "terminal.paste" when workspace.CanSendTerminalInput:
                if (Clipboard.GetText() is { Length: > 0 and <= 65536 } paste && !paste.Any(char.IsControl))
                    Send("paste", paste);
                break;
            case "version.live": await workspace.RunVersionAsync(EvidenceSource.SshClish); break;
            case "version.sample": await workspace.RunVersionAsync(EvidenceSource.Sample); break;
            case "catalog.run":
                if (FindCommand(request.Text("id", 150)) is { Query: not null } selected)
                {
                    workspace.SelectedDiagnostic = selected;
                    if (workspace.DiagnosticRequiresExpert && workspace.CanEnterExpert)
                    {
                        Send("navigate", "terminal");
                        await workspace.ChangeShellAsync(GaiaShellMode.Expert);
                    }
                    else
                    {
                        if (await workspace.RunDiagnosticAsync() is { } run)
                            Send("catalogResult", new { entry = selected.Id, result = RecordData(run) });
                    }
                }
                break;
            case "triage.run":
                string workflowId = request.Text("workflow", 32);
                string stepId = request.Text("step", 32);
                string requestId = request.Text("request", 32);
                var step = TriageWorkflow.All.FirstOrDefault(flow => flow.Id == workflowId)?.Steps.FirstOrDefault(candidate => candidate.Id == stepId);
                if (step?.EntryId is { } check && FindCommand(check) is { Query: { } query } entryToCheck && workspace.HasOpenSession)
                {
                    workspace.SelectedDiagnostic = entryToCheck;
                    if (workspace.CanRunDiagnostic && (query.Mode != GaiaShellMode.Expert || workspace.InExpert) &&
                        await workspace.RunDiagnosticAsync() is { } checkedRun)
                    {
                        string baselineId = request.Text("baseline", 32);
                        var baseline = workspace.DiagnosticRuns.FirstOrDefault(run => RecordId(run) == baselineId);
                        Send("triageResult", new { request = requestId, result = RecordData(checkedRun),
                            comparison = TriageEvidence.Compare(baseline, checkedRun) });
                        break;
                    }
                }
                Send("triageResult", new { request = requestId, error = "Kontrol başlatılamadı. Açık SSH oturumunu ve kabuk durumunu kontrol et." });
                break;
            case "catalog.source":
                if (FindCommand(request.Text("id", 150)) is { } source)
                {
                    if (source.Source is { } url) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                }
                break;
            case "community.open":
                if (guides?.Cases.FirstOrDefault(item => item.Id == request.Text("id", 48)) is { } example)
                    Process.Start(new ProcessStartInfo(example.Source) { UseShellExecute = true });
                break;
            case "guides.import":
                ImportGuides();
                break;
            case "updates.checksum" when !updating:
                ChooseUpdateChecksum();
                break;
            case "updates.install":
            case "updates.rollback":
            case "updates.restart":
                await UpdateAsync(request);
                break;
            case "record.read":
                if (FindRecord(request) is { } read) SendRecord(read);
                break;
            case "record.save":
                if (FindRecord(request) is { } save) await SaveAsync("komut-kaydi", save.ExportText());
                break;
            case "record.saveAll":
                await SaveAsync("komut-kayitlari", string.Join("\n\n", workspace.DiagnosticRuns.Reverse().Select(x => x.ExportText())));
                break;
            case "record.review":
                if (FindRecord(request) is { } review)
                {
                    string selection = request.Text("selection", Infrastructure.ModelReviewClient.MaxContextLength);
                    string output = selection.Length > 0 && review.Output.Contains(selection, StringComparison.Ordinal)
                        ? selection : review.Output.Length == 0 ? review.Status : review.Output;
                    PrepareReview($"{review.Command}\n\n{output}", review.Command, false);
                }
                break;
            case "model.status": PrepareReview(workspace.Notice, "Son durum", false); break;
            case "file.upload":
            case "file.download":
            case "capture.remote":
            case "capture.local": await work.FileAsync(request); break;
            case "file.cancel": work.CancelTransfer(); break;
            case "capture.find": work.FindPackets(request); break;
            case "capture.read": work.ReadPacket(request); break;
            case "model.send": await work.AskAsync(request); break;
            case "model.cancel": work.CancelModel(); break;
        }
    }

    private void ImportGuides()
    {
        var dialog = new OpenFileDialog { Filter = preferences.Pick("TraceKite rehber paketi|*.json", "TraceKite guide pack|*.json") };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            using var stream = File.OpenRead(dialog.FileName);
            var incoming = CommunityGuides.Read(stream);
            if (incoming.Revision <= CommunityGuides.Load(guidePath).Revision)
                throw new InvalidDataException("Bu rehber paketi mevcut revizyondan daha yeni değil.");
            var choice = MessageBox.Show(this, preferences.Pick(
                $"Rehber revizyonu {incoming.Revision} · Vaka sayısı {incoming.Cases.Length}\n\nBu rehber paketini kullanmak istiyor musun?",
                $"Guide revision {incoming.Revision} · Case count {incoming.Cases.Length}\n\nUse this guide pack?"),
                preferences.Pick("TraceKite · Rehber güncellemesi", "TraceKite · Guide update"),
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (choice != MessageBoxResult.Yes) return;
            if (!incoming.TrySaveNewer(guidePath))
                throw new InvalidDataException("Bu rehber paketi mevcut revizyondan daha yeni değil.");
            guides = incoming;
            Send("community", incoming);
            updateNotice = "Rehberler güncellendi. Yeni vakalar ilgili konularda açılabilir.";
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            updateNotice = exception is InvalidDataException ? exception.Message : "Rehber dosyası okunamadı veya kaydedilemedi.";
        }
        SendUpdateState();
    }

    private async Task UpdateAsync(WorkbenchRequest request)
    {
        if (updating) return;
        if (workspace.HasOpenSession || workspace.IsBusy || work.IsBusy)
        {
            updateNotice = "Önce SSH oturumunu kapat ve çalışan işlemlerin bitmesini bekle.";
            SendUpdateState();
            return;
        }
        try
        {
            if (request.Op == "updates.restart")
            {
                if (!updates.RestartPending) return;
                PortableUpdates.Start(updates.RootExe);
                Close();
                return;
            }
            if (request.Op == "updates.rollback")
            {
                if (MessageBox.Show(this, preferences.Pick("Bir önce etkin olan kuruluma dönülsün mü?", "Restore the previously active release?"),
                    preferences.Pick("TraceKite · Güncellemeler", "TraceKite · Updates"),
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return;
                updates.Rollback();
                updateNotice = "Önceki kurulum hazır. Geçiş için TraceKite’ı yeniden başlat.";
                return;
            }
            string hash = PortableUpdates.ParseChecksum(request.Text("hash", PortableUpdates.MaxChecksumLength));
            var dialog = new OpenFileDialog
            {
                Filter = preferences.Pick("TraceKite Windows paketi|*.zip", "TraceKite Windows package|*.zip"),
                Title = preferences.Pick("TraceKite güncelleme ZIP’ini seç", "Choose the TraceKite update ZIP")
            };
            if (dialog.ShowDialog(this) != true)
            {
                updateNotice = "Paket seçimi iptal edildi.";
                return;
            }
            var package = dialog.FileName;
            updateFile = Path.GetFileName(package);
            updating = true;
            updateNotice = "Paket doğrulanıyor ve güncelleme hazırlanıyor…";
            SendUpdateState();
            SendState();
            bool installed = await Task.Run(() => updates.Activate(package, hash));
            updateNotice = updates.RestartPending ? "Paket hazır. Etkinleştirmek için TraceKite’ı yeniden başlat."
                : installed ? "Paket etkin." : "Seçilen paket zaten çalışıyor.";
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or Win32Exception)
        {
            updateNotice = exception switch
            {
                InvalidDataException => exception.Message,
                UnauthorizedAccessException => "TraceKite klasörüne veya pakete erişim reddedildi. Klasörün yazma iznini ve paketin konumunu kontrol et.",
                PathTooLongException => "Kurulum ya da ZIP yolu Windows için çok uzun. Daha kısa bir klasörde tekrar dene.",
                FileNotFoundException => "Seçilen dosya bulunamadı. ZIP’i tekrar seç.",
                Win32Exception => "TraceKite yeniden başlatılamadı. Pencereyi kapatıp aynı TraceKite.exe’yi tekrar aç.",
                IOException when (exception.HResult & 0xffff) is 32 or 33 =>
                    "Güncelleme dosyası başka bir işlem tarafından kullanılıyor. Diğer TraceKite pencerelerini ve ZIP’i açan programı kapatıp tekrar dene.",
                _ => "Güncelleme dosyaya yazılamadı. Paketin okunabilirliğini, klasörün yazma iznini ve boş disk alanını kontrol et."
            };
        }
        finally
        {
            updating = false;
            SendUpdateState();
            SendState();
        }
    }

    private void ChooseUpdateChecksum()
    {
        var dialog = new OpenFileDialog
        {
            Filter = preferences.Pick("SHA-256 dosyası|*.sha256;*.txt", "SHA-256 file|*.sha256;*.txt"),
            Title = preferences.Pick("Pakete ait SHA-256 dosyasını seç", "Choose the package SHA-256 file")
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            Send("updateChecksum", PortableUpdates.ReadChecksum(dialog.FileName));
            updateNotice = "SHA-256 alındı. Şimdi aynı paketin ZIP dosyasını seç.";
        }
        catch (InvalidDataException exception) { updateNotice = exception.Message; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        { updateNotice = "SHA-256 dosyası okunamadı. Dosyayı ve erişim iznini kontrol et."; }
        SendUpdateState();
    }

    private void SendUpdateState()
    {
        var status = updates.GetStatus();
        Send("updateState", new
        {
            updates.Root, status.CanRollback, status.RestartPending, status.Running, status.Selected,
            file = updateFile, busy = updating, notice = updateNotice,
            guideRevision = guides?.Revision, guideCount = guides?.Cases.Length
        });
    }

    private static TroubleshootingEntry? FindCommand(string id) => TroubleshootingCatalog.Entries.FirstOrDefault(x => x.Id == id);
    internal static bool HasCommandPlaceholders(string command) =>
        command.Contains("<arayuz>", StringComparison.OrdinalIgnoreCase) ||
        command.Contains("<hedef>", StringComparison.OrdinalIgnoreCase) ||
        command.Contains("<sar_dosyasi>", StringComparison.OrdinalIgnoreCase) ||
        command.Contains("<dizin>", StringComparison.OrdinalIgnoreCase);
    private DiagnosticRun? FindRecord(WorkbenchRequest request) =>
        workspace.DiagnosticRuns.FirstOrDefault(x => RecordId(x) == request.Text("id", 32));
    private static string RecordId(DiagnosticRun run) => run.Time.UtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private static object RecordData(DiagnosticRun run) => new { id = RecordId(run), run.Command, run.Status, run.Output, time = run.DisplayTime };
    private void SendRecord(DiagnosticRun run) => Send("record", RecordData(run));

    private async Task SaveAsync(string name, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var dialog = new SaveFileDialog { Filter = preferences.Pick("Metin dosyası|*.txt", "Text file|*.txt"), DefaultExt = ".txt",
            FileName = $"TraceKite-{name}-{DateTime.Now:yyyyMMdd-HHmmss}.txt", OverwritePrompt = true };
        if (dialog.ShowDialog(this) != true) return;
        await TerminalTextExport.WriteAsync(dialog.FileName, text);
        workspace.ShowStatus("Metin dosyası kaydedildi.");
    }

    private void PrepareReview(string text, string source, bool tail)
    {
        text = TroubleshootingCatalog.CleanOutput(text);
        const int limit = Infrastructure.ModelReviewClient.MaxContextLength;
        bool excerpt = text.Length > limit;
        if (excerpt) text = tail ? text[(text.Length - limit + (char.IsLowSurrogate(text[^limit]) ? 1 : 0))..] :
            text[..(limit - (char.IsHighSurrogate(text[limit - 1]) ? 1 : 0))];
        Send("review", new { text, source, excerpt });
    }

    private Task<bool> ConfirmHostAsync(SshHostIdentity identity, CancellationToken token) =>
        Dispatcher.InvokeAsync(() => MessageBox.Show(this, $"{identity.Host}:{identity.Port}\n\n{identity.Fingerprint}\n\n" +
            preferences.Pick("Güvenilir bir kaynaktan doğruladığınız parmak izi bununla eşleşiyor mu?",
                "Does this fingerprint match the one you verified against a trusted source?"),
            preferences.Pick("TraceKite · Cihaz parmak izi", "TraceKite · Device fingerprint"),
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes,
            DispatcherPriority.Normal, token).Task;

    private void OnWorkspaceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!workspace.HasOpenSession && args.PropertyName == nameof(WorkspaceViewModel.HasOpenSession))
            work.CancelDeviceTransfer();
        if (statePending || disposed) return;
        statePending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { statePending = false; SendState(); });
    }

    private void OnTerminalOutput(object? sender, string output) => Send("output", output);
    private void OnTerminalOpened(object? sender, string output) => Send("terminalOpened", output);

    private void SendEditor() => Send("editor", new
    {
        name = workspace.ProfileName, workspace.Host, workspace.Port, workspace.Username,
        publicKey = workspace.HostPublicKey, auth = workspace.Authentication.ToString()
    });

    private void SendState() => Send("state", new
    {
        workspace.Notice, workspace.ActiveDevice, workspace.SessionStatus, workspace.HasOpenSession, workspace.InExpert,
        workspace.IsBusy, canConnect = workspace.CanConnect && !updating, workspace.CanDisconnect, workspace.CanSendTerminalInput, workspace.ExpertPasswordPending,
        workspace.CanEditProfile, workspace.CanEnterExpert, workspace.CanReturnClish, workspace.CanCancel, workspace.CanRunSsh,
        workspace.CanRunTransferredCommand, workspace.IsTerminalReady, workspace.HasTerminalTranscript,
        workspace.CanTransferFiles, workspace.TransferDevice,
        workspace.Release, workspace.Build, workspace.Kernel, workspace.Edition, workspace.ResultStatus, workspace.EvidenceLabel,
        selected = workspace.SelectedProfile?.Id, host = workspace.SelectedProfile?.Host,
        profiles = workspace.Profiles.Select(x => new { x.Id, x.Name, x.Host, x.Port, auth = x.Authentication.ToString() }),
        history = workspace.History,
        records = workspace.DiagnosticRuns.Select(x => new { id = RecordId(x), x.Device, x.Command, x.Status, time = x.DisplayTime })
    });

    private void Send(string kind, object value)
    {
        if (!ready || disposed) return;
        try { Renderer.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { kind, value }, Json)); }
        catch (Exception exception) when (exception is COMException or InvalidOperationException)
        { OnProcessFailure(CoreWebView2ProcessFailedKind.RenderProcessExited); }
    }

    private void OnMinimize(object sender, RoutedEventArgs args) => SystemCommands.MinimizeWindow(this);
    private void OnMaximize(object sender, RoutedEventArgs args)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
    private void OnClose(object sender, RoutedEventArgs args) => SystemCommands.CloseWindow(this);

    protected override void OnClosing(CancelEventArgs args)
    {
        base.OnClosing(args);
        if (!workspace.IsBusy && !work.IsBusy && !updating) return;
        args.Cancel = true;
        closePending = true;
        workspace.CancelQuery();
        work.CancelAll();
    }

    protected override void OnClosed(EventArgs args)
    {
        disposed = true;
        workspace.PropertyChanged -= OnWorkspaceChanged;
        workspace.TerminalOutput -= OnTerminalOutput;
        workspace.TerminalOpened -= OnTerminalOpened;
        if (!compatibility) workspace.Disconnect();
        Renderer.Dispose();
        base.OnClosed(args);
    }
}

internal sealed class WorkbenchRequest(string op, JsonElement fields)
{
    public string Op { get; } = op;

    internal static bool TryParse(string json, out WorkbenchRequest request)
    {
        request = null!;
        if (json.Length > 1_700_000) return false;
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("op", out var code) ||
                code.ValueKind != JsonValueKind.String || code.GetString() is not { Length: > 0 and <= 24 } value)
                return false;
            request = new WorkbenchRequest(value, root.Clone());
            return true;
        }
        catch (JsonException) { return false; }
    }

    public string Text(string key, int max)
    {
        if (!fields.TryGetProperty(key, out var field)) return "";
        if (field.ValueKind != JsonValueKind.String || field.GetString() is not { } text || text.Length > max)
            throw new ArgumentException("Arayüzden gelen alan geçersiz veya çok uzun.");
        return text;
    }

    public int Integer(string key) =>
        fields.TryGetProperty(key, out var field) && field.ValueKind == JsonValueKind.Number && field.TryGetInt32(out int value) ? value : -1;

    public SecureString Secret(string key, int max)
    {
        string text = Text(key, max);
        var secure = new SecureString();
        foreach (char value in text) secure.AppendChar(value);
        secure.MakeReadOnly();
        return secure;
    }
}
