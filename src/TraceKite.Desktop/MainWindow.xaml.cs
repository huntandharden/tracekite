using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using TraceKite.Application;
using TraceKite.Domain;

namespace TraceKite.Desktop;

public partial class MainWindow : Window
{
    private readonly WorkspaceViewModel viewModel;
    private bool closePending;
    private int terminalGeneration;
    private GaiaShellMode? draftMode;
    private GaiaShellMode? transferredMode;

    public MainWindow(WorkspaceViewModel viewModel)
    {
        this.viewModel = viewModel;
        InitializeComponent();
        ApplyCompatibilityLanguage();
        GuidedFlowPicker.ItemsSource = TriageWorkflow.All;
        DataContext = viewModel;
        viewModel.PropertyChanged += OnWorkspaceStateChanged;
        viewModel.TerminalOpened += OnTerminalOpened;
        viewModel.TerminalOutput += OnTerminalOutput;
        SessionTerminal.InputReceived += OnTerminalInput;
        SessionTerminal.SizeReceived += OnTerminalSize;
        SessionTerminal.StatusChanged += (_, message) => viewModel.ShowStatus(message);
        UpdateFileActions();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        await viewModel.LoadAsync();
    }

    private void OnMinimizeWindow(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void OnToggleMaximizeWindow(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(this);
        else
            SystemCommands.MaximizeWindow(this);
    }

    private void OnCloseWindow(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private void OnNewProfile(object sender, RoutedEventArgs e)
    {
        ConnectionTab.IsSelected = true;
        viewModel.NewProfile();
        ProfileNameInput.Focus();
    }

    private async void OnSaveProfile(object sender, RoutedEventArgs e) => await viewModel.SaveProfileAsync();
    private async void OnRunSample(object sender, RoutedEventArgs e)
    {
        QueryPasswordInput.Clear();
        await viewModel.RunVersionAsync(EvidenceSource.Sample);
    }

    private async void OnRunSsh(object sender, RoutedEventArgs e) => await viewModel.RunVersionAsync(EvidenceSource.SshClish);
    private async void OnRunDiagnostic(object sender, RoutedEventArgs e)
    {
        if (viewModel.DiagnosticRequiresExpert)
        {
            TerminalTab.IsSelected = true;
            await ChangeShellAsync(GaiaShellMode.Expert);
            return;
        }
        await viewModel.RunDiagnosticAsync();
    }
    private async void OnConnect(object sender, RoutedEventArgs e) => await ConnectAsync();
    private async void OnConnectKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await ConnectAsync();
    }

    private async Task ConnectAsync()
    {
        if (!viewModel.CanConnect) return;
        using var password = QueryPasswordInput.SecurePassword;
        QueryPasswordInput.Clear();
        await viewModel.ConnectAsync(password, ConfirmHostAsync);
        if (password.Length == 0)
            QueryPasswordInput.Focus();
    }

    private async void OnEnterExpert(object sender, RoutedEventArgs e) =>
        await ChangeShellAsync(GaiaShellMode.Expert);

    private async void OnReturnClish(object sender, RoutedEventArgs e) =>
        await ChangeShellAsync(GaiaShellMode.Clish);

    private async Task ChangeShellAsync(GaiaShellMode mode)
    {
        await viewModel.ChangeShellAsync(mode);
        SessionTerminal.FocusTerminal();
    }

    private void OnDisconnect(object sender, RoutedEventArgs e) => viewModel.Disconnect();
    private void OnCopyTerminal(object sender, RoutedEventArgs e) => SessionTerminal.CopyOutput();
    private void OnClearTerminal(object sender, RoutedEventArgs e) => SessionTerminal.ClearOutput();

    private async void OnSaveTerminal(object sender, RoutedEventArgs e) =>
        await SaveTextAsync("CLI oturumunu kaydet", "oturum", viewModel.TerminalExportText());

    private async void OnSaveDiagnosticOutput(object sender, RoutedEventArgs e) =>
        await SaveTextAsync("Komut kaydını kaydet", "komut-kaydi", CurrentCommandRecord()?.ExportText() ?? "");

    private async void OnSaveAllCommandRecords(object sender, RoutedEventArgs e) =>
        await SaveTextAsync("Komut kayıtlarını kaydet", "komut-kayitlari",
            string.Join("\n\n", viewModel.DiagnosticRuns.Reverse().Select(record => record.ExportText())));

    private async Task SaveTextAsync(string title, string kind, string output)
    {
        if (string.IsNullOrWhiteSpace(output)) return;
        var dialog = new SaveFileDialog
        {
            Title = title,
            Filter = "Metin dosyası (*.txt)|*.txt",
            DefaultExt = ".txt",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = $"TraceKite-{kind}-{DateTime.Now:yyyyMMdd-HHmmss}.txt"
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            await TerminalTextExport.WriteAsync(dialog.FileName, output);
            viewModel.ShowStatus($"{Path.GetFileName(dialog.FileName)} kaydedildi.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            viewModel.ShowStatus("Metin dosyası kaydedilemedi. Yazılabilir bir klasör seçin.");
        }
    }

    private void OnCopyOutput(object sender, RoutedEventArgs e) =>
        CopyText(CurrentCommandRecord()?.Output, "Çıktı kopyalandı.");

    private void OnCopyCommand(object sender, RoutedEventArgs e) =>
        CopyText(viewModel.SelectedCommandRun?.Command, "Komut kopyalandı.");

    private void CopyText(string? text, string status)
    {
        if (string.IsNullOrEmpty(text)) return;
        try { Clipboard.SetText(text); viewModel.ShowStatus(status); }
        catch (ExternalException) { viewModel.ShowStatus("Pano kullanılamadı."); }
    }

    private DiagnosticRun? CurrentCommandRecord() => CommandRecordsTab.IsSelected
        ? viewModel.SelectedCommandRun : viewModel.PreviewRun;

    private void OnNavigate(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: TabItem tab })
            tab.IsSelected = true;
    }

    private readonly UiPreferences compatibilityPreferences = new(App.WorkspaceDirectory);

    private void ApplyCompatibilityLanguage()
    {
        CompatibilityHelp.Content = compatibilityPreferences.Pick("Yardım", "Help");
        CompatibilityAbout.Content = compatibilityPreferences.Pick("Hakkında", "About");
        CompatibilityLanguage.Content = compatibilityPreferences.Pick("English", "Türkçe");
        Title = compatibilityPreferences.Pick("TraceKite · Uyumluluk modu", "TraceKite · Compatibility mode");
    }

    private void OnCompatibilityLanguage(object sender, RoutedEventArgs e)
    {
        try
        {
            compatibilityPreferences.SetLanguage(compatibilityPreferences.Language == "en" ? "tr" : "en");
            ApplyCompatibilityLanguage();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            viewModel.ShowStatus(compatibilityPreferences.Pick("Dil seçimi kaydedilemedi.", "The language preference could not be saved."));
        }
    }

    private void OnCompatibilityHelp(object sender, RoutedEventArgs e) =>
        MessageBox.Show(this, compatibilityPreferences.Pick(
            "Cihazlar’dan bir profil seç ve Bağlan’a bas. İlk bağlantıda cihazın parmak izini güvenilir kaynaktan doğrula. " +
            "Expert parolasını terminalde gir. Sorun Giderme’de belirtiyi seç ve çıktıları Komut Kayıtları’ndan kaydet. " +
            "Dosyalar ve PCAP bölümünde cihazdaki tam yolu yaz. Model İnceleme’de çıktıyı göndermeden önce gözden geçir.",
            "Select a profile in Devices and connect. Verify the host fingerprint against a trusted source on first connection. " +
            "Enter the Expert password in the terminal. Pick a symptom in Troubleshooting and save output in Command Records. " +
            "Use the full device path in Files and PCAP. Review any output you share in Model Review."),
            $"TraceKite · {CompatibilityHelp.Content}", MessageBoxButton.OK, MessageBoxImage.Information);

    private void OnCompatibilityAbout(object sender, RoutedEventArgs e) =>
        MessageBox.Show(this, $"TraceKite {UiPreferences.Version}\n\n" + compatibilityPreferences.Pick(
            "Check Point Gaia için bağımsız Windows tanılama aracı\nUyumluluk modu\n\nYerel veriler",
            "Independent Windows diagnostic tool for Check Point Gaia\nCompatibility mode\n\nLocal data") +
            "  %LOCALAPPDATA%\\TraceKite", $"TraceKite · {CompatibilityAbout.Content}", MessageBoxButton.OK, MessageBoxImage.Information);

    private void OnOpenCommandRecords(object sender, RoutedEventArgs e)
    {
        if (viewModel.PreviewRun is { } run)
            viewModel.SelectedCommandRun = run;
        CommandRecordsTab.IsSelected = true;
    }

    private void OnOpenTerminalCommandRecord(object sender, RoutedEventArgs e)
    {
        if (viewModel.LastTerminalCommandRun is not { } run) return;
        viewModel.SelectedCommandRun = run;
        CommandRecordsTab.IsSelected = true;
    }

    private void OnTerminalOpened(object? sender, string initialOutput)
    {
        terminalGeneration++;
        CloseTransferredCommand();
        RemoteFileInput.Clear();
        ResetTransferAccount();
        SessionTerminal.Reset(initialOutput);
        if (guidedResult is not null || guidedHistory.Count != 0) ResetGuided();
        if (resumeGuidedOnConnect)
        {
            resumeGuidedOnConnect = false;
            TroubleshootingTab.IsSelected = true;
        }
        else TerminalTab.IsSelected = true;
        SessionTerminal.FocusTerminal();
    }

    private void OnTerminalOutput(object? sender, string output) => SessionTerminal.Write(output);
    private async void OnTerminalInput(object? sender, string input) => await viewModel.SendTerminalInputAsync(input);
    private async void OnTerminalSize(object? sender, (int Columns, int Rows) size) => await viewModel.ResizeTerminalAsync(size.Columns, size.Rows);

    private void OnPrepareDiagnostic(object sender, RoutedEventArgs e)
    {
        if (viewModel.SelectedDiagnostic is { HasUsableCommand: true } entry)
            ShowCommandDraft(entry.Command, entry.ShellMode);
    }

    private void OnReuseRecordedCommand(object sender, RoutedEventArgs e)
    {
        if (viewModel.SelectedCommandRun is { } run)
            ShowCommandDraft(run.Command);
    }

    private void ShowCommandDraft(string command, GaiaShellMode? mode = null)
    {
        draftMode = mode;
        TerminalTab.IsSelected = true;
        CommandDraftPanel.Visibility = Visibility.Visible;
        CommandDraftInput.Text = command;
        CommandDraftInput.Focus();
    }

    private void OnCloseDraft(object sender, RoutedEventArgs e) => CloseDraft();

    private void CloseDraft()
    {
        draftMode = null;
        CommandDraftInput.Clear();
        CommandDraftPanel.Visibility = Visibility.Collapsed;
        SessionTerminal.FocusTerminal();
    }

    private void OnDraftChanged(object sender, TextChangedEventArgs e) => UpdateDraftState();

    private void UpdateDraftState()
    {
        if (InsertDraftButton is not null)
            InsertDraftButton.IsEnabled = viewModel.CanRunTransferredCommand && IsSingleCommand(CommandDraftInput.Text);
        if (RunTransferredButton is not null)
        {
            var activeMode = viewModel.InExpert ? GaiaShellMode.Expert : GaiaShellMode.Clish;
            bool modeMatches = transferredMode is null || transferredMode == activeMode;
            bool incomplete = WorkbenchWindow.HasCommandPlaceholders(TransferredCommandInput.Text);
            RunTransferredButton.IsEnabled = viewModel.CanRunTransferredCommand && modeMatches && !incomplete && IsSingleCommand(TransferredCommandInput.Text);
            if (TransferredModeHint is not null)
            {
                TransferredModeHint.Text = modeMatches ? "" : $"Bu komut {transferredMode} gerektiriyor. Üst çubuktan kabuğu değiştir.";
                if (modeMatches && incomplete) TransferredModeHint.Text = "Komut taslağındaki yer tutucuları doldur.";
                TransferredModeHint.Visibility = modeMatches && !incomplete ? Visibility.Collapsed : Visibility.Visible;
            }
        }
    }

    private static bool IsSingleCommand(string text) => !string.IsNullOrWhiteSpace(text) &&
        text.Length < 65536 && !text.Any(char.IsControl);

    private void OnCopyDraft(object sender, RoutedEventArgs e)
    {
        if (CommandDraftInput.Text.Length == 0) return;
        try { Clipboard.SetText(CommandDraftInput.Text); viewModel.ShowStatus("Komut taslağı kopyalandı."); }
        catch (ExternalException) { viewModel.ShowStatus("Pano kullanılamadı."); }
    }

    private void OnInsertDraft(object sender, RoutedEventArgs e)
    {
        UpdateDraftState();
        if (!InsertDraftButton.IsEnabled) return;
        string command = CommandDraftInput.Text;
        var mode = draftMode;
        CloseDraft();
        ShowTransferredCommand(command, mode);
    }

    private void ShowTransferredCommand(string command, GaiaShellMode? mode)
    {
        transferredMode = mode;
        TransferredCommandPanel.Visibility = Visibility.Visible;
        TransferredCommandInput.Text = command;
        TransferredCommandInput.CaretIndex = command.Length;
        UpdateDraftState();
        if (!TransferredCommandInput.Focus())
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (TransferredCommandInput.IsVisible) TransferredCommandInput.Focus();
            });
    }

    private void CloseTransferredCommand()
    {
        transferredMode = null;
        TransferredCommandInput.Clear();
        TransferredCommandPanel.Visibility = Visibility.Collapsed;
    }

    private void OnDiscardTransferredCommand(object sender, RoutedEventArgs e)
    {
        CloseTransferredCommand();
        SessionTerminal.FocusTerminal();
    }

    private async void OnTransferredCommandKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await RunTransferredCommandAsync();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            OnDiscardTransferredCommand(sender, e);
        }
    }

    private async void OnRunTransferredCommand(object sender, RoutedEventArgs e) => await RunTransferredCommandAsync();

    private async Task RunTransferredCommandAsync()
    {
        UpdateDraftState();
        if (!RunTransferredButton.IsEnabled) return;
        string command = TransferredCommandInput.Text;
        var mode = transferredMode;
        int generation = terminalGeneration;
        CloseTransferredCommand();
        SessionTerminal.FocusTerminal();
        if (!await viewModel.RunTransferredCommandAsync(command) && generation == terminalGeneration && viewModel.HasOpenSession &&
            TransferredCommandPanel.Visibility != Visibility.Visible)
            ShowTransferredCommand(command, mode);
    }

    private Task<bool> ConfirmHostAsync(SshHostIdentity identity, CancellationToken cancellationToken) =>
        Dispatcher.InvokeAsync(() => MessageBox.Show(this,
            $"{identity.Host} · SSH portu {identity.Port}\n\n{identity.Fingerprint}\n\n" +
            "Bu parmak izini cihaz yöneticinizden veya güvenilir cihaz konsolundan doğruladıysanız Evet’i seçin. " +
            "TraceKite bu cihazı profilinize kaydeder ve sonra parola ile bağlanır.",
            "TraceKite · İlk bağlantıda cihaz doğrulama", MessageBoxButton.YesNo, MessageBoxImage.Question,
            MessageBoxResult.No) == MessageBoxResult.Yes, DispatcherPriority.Normal, cancellationToken).Task;

    private void OnOpenSource(object sender, RoutedEventArgs e)
    {
        if (viewModel.SelectedDiagnostic?.Source is not { } source)
            return;
        try
        {
            Process.Start(new ProcessStartInfo(source) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            MessageBox.Show(this, source, "TraceKite · Üretici kaynağı", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
    private void OnCancel(object sender, RoutedEventArgs e) => viewModel.CancelQuery();

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!viewModel.IsBusy && fileWork is null && modelWork is null)
            return;
        e.Cancel = true;
        closePending = true;
        viewModel.CancelQuery();
        fileWork?.Cancel();
        modelWork?.Cancel();
    }

    protected override void OnClosed(EventArgs e)
    {
        ModelKeyInput.Clear();
        ResetTransferAccount();
        QueryPasswordInput.Clear();
        viewModel.Disconnect();
        viewModel.TerminalOpened -= OnTerminalOpened;
        viewModel.TerminalOutput -= OnTerminalOutput;
        viewModel.PropertyChanged -= OnWorkspaceStateChanged;
        SessionTerminal.CloseSurface();
        base.OnClosed(e);
    }

    private void OnWorkspaceStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkspaceViewModel.SelectedProfile) && guidedStep is not null && !viewModel.HasOpenSession)
            ResetGuided();
        else if (e.PropertyName is nameof(WorkspaceViewModel.CanRunSsh) or nameof(WorkspaceViewModel.HasOpenSession))
            RenderGuided();
        if (e.PropertyName is nameof(WorkspaceViewModel.SelectedProfile) or nameof(WorkspaceViewModel.Authentication))
            QueryPasswordInput.Clear();
        if (e.PropertyName == nameof(WorkspaceViewModel.IsBusy))
            CompletePendingClose();
        if (e.PropertyName is nameof(WorkspaceViewModel.CanSendTerminalInput) or nameof(WorkspaceViewModel.IsTerminalReady))
        {
            SessionTerminal.SetInputEnabled(viewModel.CanSendTerminalInput);
            UpdateDraftState();
        }
        if (e.PropertyName == nameof(WorkspaceViewModel.ExpertPasswordPending))
            SessionTerminal.SetPasswordEntry(viewModel.ExpertPasswordPending);
        if (e.PropertyName == nameof(WorkspaceViewModel.CanRunTransferredCommand))
            UpdateDraftState();
        if (e.PropertyName == nameof(WorkspaceViewModel.CanTransferFiles))
            UpdateFileActions();
        if (e.PropertyName == nameof(WorkspaceViewModel.HasOpenSession) && !viewModel.HasOpenSession)
        {
            CloseTransferredCommand();
            ResetTransferAccount();
            if (fileWorkUsesDevice) fileWork?.Cancel();
        }
    }

    private void CompletePendingClose()
    {
        if (closePending && !viewModel.IsBusy && fileWork is null && modelWork is null)
        {
            closePending = false;
            Dispatcher.BeginInvoke(Close);
        }
    }
}
