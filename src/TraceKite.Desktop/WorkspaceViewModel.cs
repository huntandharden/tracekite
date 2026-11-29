using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security;
using System.Text;
using System.Windows.Threading;
using TraceKite.Application;
using TraceKite.Domain;

namespace TraceKite.Desktop;

public sealed class WorkspaceViewModel(IWorkspaceStore store, ReadGaiaVersion readVersion, IGaiaCommandReader diagnostics,
    IGaiaFileTransfer? fileTransfer = null) : INotifyPropertyChanged
{
    private DeviceProfile? selectedProfile;
    private CancellationTokenSource? queryCancellation;
    private bool isBusy;
    private string profileName = "";
    private string host = "";
    private string port = "22";
    private string username = "";
    private string hostPublicKey = "";
    private SshAuthentication authentication;
    private string notice = "Başlamak için örnek sorguyu çalıştırın veya cihaz profili ekleyin.";
    private VersionRun? result;
    private string resultTarget = "";
    private string catalogSearch = "";
    private TroubleshootingTopic catalogTopic = TroubleshootingTopic.All[1];
    private string catalogVersion = "Tümü";
    private CatalogShell catalogMode;
    private TroubleshootingEntry? selectedDiagnostic = TroubleshootingCatalog.Entries.FirstOrDefault(entry => TroubleshootingTopic.All[1].Includes(entry.Category));
    private DiagnosticRun? selectedCommandRun;
    private bool recordingTerminalCommand;
    private IGaiaInteractiveSession? session;
    private DeviceProfile? transferProfile;
    private SecureString? transferCredential;
    private CancellationTokenSource? transferLifetime;
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    private const int MaxDiagnosticRuns = 100;
    private const int MaxTerminalTranscript = 2 * 1024 * 1024;
    private readonly StringBuilder terminalTranscript = new();
    private bool terminalTranscriptTrimmed;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler<string>? TerminalOutput;
    public event EventHandler<string>? TerminalOpened;
    public ObservableCollection<DeviceProfile> Profiles { get; } = [];
    public ObservableCollection<RunRow> History { get; } = [];
    public ObservableCollection<DiagnosticRun> DiagnosticRuns { get; } = [];

    public DeviceProfile? SelectedProfile
    {
        get => selectedProfile;
        set
        {
            if (selectedProfile is not null && selectedProfile != value)
                CloseSession();
            if (!Set(ref selectedProfile, value))
                return;
            ProfileName = value?.Name ?? "";
            Host = value?.Host ?? "";
            Port = value?.Port.ToString(CultureInfo.InvariantCulture) ?? "22";
            Username = value?.Username ?? "";
            HostPublicKey = value?.HostPublicKey ?? "";
            Authentication = value?.Authentication ?? SshAuthentication.PublicKey;
            Change(nameof(TrustStatus), nameof(CanRunSsh), nameof(CanRunDiagnostic), nameof(CanConnect), nameof(ActiveDevice), nameof(PreviewRun), nameof(HasPreviewRun));
        }
    }

    public string ProfileName { get => profileName; set => SetEditor(ref profileName, value); }
    public string Host { get => host; set => SetEditor(ref host, value); }
    public string Port { get => port; set => SetEditor(ref port, value); }
    public string Username { get => username; set => SetEditor(ref username, value); }
    public string HostPublicKey { get => hostPublicKey; set => SetEditor(ref hostPublicKey, value); }
    public SshAuthentication Authentication
    {
        get => authentication;
        set
        {
            if (Set(ref authentication, value))
                Change(nameof(UsesPassword), nameof(ConnectionSecretLabel), nameof(CanRunSsh), nameof(TrustStatus), nameof(CanRunDiagnostic), nameof(CanConnect));
        }
    }

    public bool UsesPassword => Authentication == SshAuthentication.Password;
    public string ConnectionSecretLabel => UsesPassword ? "SSH parolası" : "Anahtar parolası (varsa)";

    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (Set(ref isBusy, value))
            {
                Change(nameof(CanEdit), nameof(CanCancel));
                UpdateSessionState();
            }
        }
    }

    public bool CanEdit => !IsBusy;
    public bool CanCancel => queryCancellation is { IsCancellationRequested: false };
    private bool HasSavedProfile => SelectedProfile is { } profile &&
        ProfileName == profile.Name && Host == profile.Host &&
        Port == profile.Port.ToString(CultureInfo.InvariantCulture) &&
        Username == profile.Username && HostPublicKey == profile.HostPublicKey && Authentication == profile.Authentication;
    public bool CanRunSsh => !IsBusy && HasSavedProfile && (HasOpenSession ? IsTerminalReady : !UsesPassword && HostPublicKey.Length > 0);
    public bool HasOpenSession => session?.IsOpen == true;
    public bool IsTerminalReady => session?.TerminalReady == true;
    public bool CanSendTerminalInput => HasOpenSession && !IsBusy;
    public bool CanEditProfile => CanEdit && !HasOpenSession;
    public bool CanDisconnect => !IsBusy && HasOpenSession;
    public bool ExpertPasswordPending => session?.ExpertPasswordPending == true;
    public bool InExpert => HasOpenSession && session?.Mode == GaiaShellMode.Expert;
    public bool ShowEnterExpert => HasOpenSession && !InExpert;
    public bool CanEnterExpert => CanDisconnect && IsTerminalReady && ShowEnterExpert;
    public bool CanReturnClish => CanDisconnect && IsTerminalReady && InExpert;
    public string ActiveDevice => SelectedProfile?.Name ?? "Cihaz seçilmedi";
    public string SessionStatus => HasOpenSession
        ? InExpert ? "Expert" : ExpertPasswordPending ? "Expert parolası bekleniyor" : "Gaia Clish"
        : "Oturum kapalı";

    public string TrustStatus =>
        SelectedProfile is { HostKeyFingerprint: string fingerprint } profile &&
        Host == profile.Host && HostPublicKey == profile.HostPublicKey &&
        Port == profile.Port.ToString(CultureInfo.InvariantCulture)
        ? fingerprint
        : UsesPassword ? "İlk bağlantıda cihazın parmak izi sorulur." : "Sunucu açık anahtarı gerekli.";

    public IReadOnlyList<TroubleshootingTopic> CatalogTopics => TroubleshootingTopic.All;
    public IReadOnlyList<string> CatalogVersions { get; } =
        ["Tümü", .. TroubleshootingCatalog.Entries.Select(entry => entry.Version).Distinct().OrderDescending()];
    public string CatalogSearch { get => catalogSearch; set => SetFilter(ref catalogSearch, value); }
    public TroubleshootingTopic SelectedTopic
    {
        get => catalogTopic;
        set
        {
            if (value is not null && Set(ref catalogTopic, value))
                RefreshDiagnostics();
        }
    }
    public string CatalogVersion { get => catalogVersion; set => SetFilter(ref catalogVersion, value); }
    public IReadOnlyList<CatalogShell> CatalogShells { get; } = Enum.GetValues<CatalogShell>();
    public CatalogShell CatalogMode
    {
        get => catalogMode;
        set { if (Set(ref catalogMode, value)) RefreshDiagnostics(); }
    }
    public IReadOnlyList<TroubleshootingEntry> VisibleDiagnostics => TroubleshootingCatalog.Entries.Where(entry =>
        SelectedTopic.Includes(entry.Category) &&
        (CatalogMode switch
        {
            CatalogShell.Clish => entry.ShellMode == GaiaShellMode.Clish,
            CatalogShell.Expert => entry.ShellMode == GaiaShellMode.Expert,
            CatalogShell.Rehber => entry.ShellMode is null,
            _ => true
        }) &&
        (CatalogVersion == "Tümü" || entry.Version == CatalogVersion) &&
        (CatalogSearch.Length == 0 || new[] { entry.Title, entry.Purpose, entry.Command, entry.Category, entry.Version, entry.Provenance }
            .Any(text => text?.Contains(CatalogSearch.Trim(), StringComparison.CurrentCultureIgnoreCase) == true))).ToArray();
    public string DiagnosticCount => $"{VisibleDiagnostics.Count} kayıt";
    public bool CanTransferFiles => HasOpenSession && transferProfile is not null && fileTransfer is not null;
    public string TransferDevice => transferProfile is { } profile ? $"{profile.Username}@{profile.Host} · {profile.Port}" : "Bağlı cihaz yok";

    public TroubleshootingEntry? SelectedDiagnostic
    {
        get => selectedDiagnostic;
        set
        {
            if (!Set(ref selectedDiagnostic, value))
                return;
            Change(nameof(CanRunDiagnostic), nameof(HasDiagnosticSource), nameof(CanPrepareDiagnostic), nameof(DiagnosticActionHint),
                nameof(DiagnosticRequiresExpert), nameof(DiagnosticRunLabel), nameof(PreviewRun), nameof(HasPreviewRun));
        }
    }
    public bool HasDiagnosticSource => SelectedDiagnostic?.Source is not null;
    public bool CanPrepareDiagnostic => SelectedDiagnostic?.HasUsableCommand == true;
    public bool CanRunDiagnostic => CanRunSsh && (HasOpenSession
        ? SelectedDiagnostic?.Query is not null : SelectedDiagnostic?.Operation is not null);
    public bool DiagnosticRequiresExpert => HasOpenSession && !InExpert && SelectedDiagnostic?.Query?.Mode == GaiaShellMode.Expert;
    public string DiagnosticRunLabel => DiagnosticRequiresExpert ? "Expert’e Geç" : "Çalıştır";
    public string DiagnosticActionHint
    {
        get
        {
            if (SelectedDiagnostic is not { } entry) return "Bu aramada eşleşme bulunamadı.";
            if (!entry.HasUsableCommand) return "Ayrıntılar için kaynak kaydını açın.";
            if (!HasOpenSession && !CanRunSsh) return "Çalıştırmak için önce sol panelden cihaza bağlanın.";
            if (HasOpenSession && !IsTerminalReady) return "Terminaldeki işlemi tamamlayın veya Ctrl+C ile durdurun.";
            if (entry.Query is null) return "Komutu terminalde hazırlayıp parametrelerini gözden geçirin.";
            if (!HasOpenSession && entry.Operation is null) return "Bu sorgu için etkileşimli bir SSH oturumu açın.";
            return DiagnosticRequiresExpert ? "Bu komut için önce terminalde Expert’e geç." : "";
        }
    }
    public bool CanConnect => !IsBusy && HasSavedProfile && !HasOpenSession && (UsesPassword || HostPublicKey.Length > 0);
    public DiagnosticRun? SelectedCommandRun
    {
        get => selectedCommandRun;
        set
        {
            if (Set(ref selectedCommandRun, value))
                Change(nameof(HasSelectedCommandRun));
        }
    }
    public bool HasSelectedCommandRun => SelectedCommandRun is not null;
    public bool HasDiagnosticRuns => DiagnosticRuns.Count > 0;
    public DiagnosticRun? LastTerminalCommandRun { get; private set; }
    public bool HasLastTerminalCommandRun => LastTerminalCommandRun is not null;
    public bool CanRunTransferredCommand => CanSendTerminalInput && IsTerminalReady && !recordingTerminalCommand;
    public DiagnosticRun? PreviewRun => SelectedDiagnostic is { } command && SelectedProfile is { } profile
        ? DiagnosticRuns.FirstOrDefault(run => run.Command == command.Command && run.DeviceId == profile.Id &&
            run.Host == profile.Host && run.Port == profile.Port) : null;
    public bool HasPreviewRun => PreviewRun is not null;
    public bool HasTerminalTranscript => terminalTranscript.Length > 0;

    public string Notice { get => notice; private set => Set(ref notice, value); }
    public string EvidenceLabel => result is null ? "Sorgu bekleniyor" : RunRow.SourceLabel(result.Source);
    public string ResultStatus => result is null ? "Henüz sonuç yok" : RunRow.StatusLabel(result.Status);
    public string ResultTarget => resultTarget;
    public string Release => Display(result?.Version?.Release);
    public string Build => Display(result?.Version?.Build);
    public string Kernel => Display(result?.Version?.Kernel);
    public string Edition => Display(result?.Version?.Edition);

    public async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            ReplaceProfiles(await store.LoadProfilesAsync());
            SetHistory(await store.LoadRunsAsync());
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            Notice = "Yerel veriler okunamadı. Mevcut kayıtlar korundu.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void NewProfile()
    {
        if (!CanEditProfile)
            return;
        SelectedProfile = null;
        ProfileName = "";
        Host = "";
        Port = "22";
        Username = "";
        HostPublicKey = "";
        Authentication = SshAuthentication.PublicKey;
        Notice = "Yeni cihaz profilini doldurun.";
    }

    public async Task SaveProfileAsync()
    {
        if (!CanEditProfile)
            return;

        IsBusy = true;
        try
        {
            if (!int.TryParse(Port, NumberStyles.None, CultureInfo.InvariantCulture, out var portNumber))
                throw new ArgumentException("SSH portunu sayı olarak girin.");
            var existing = SelectedProfile;
            var profile = DeviceProfile.Create(existing?.Id ?? Guid.NewGuid(), ProfileName, Host, portNumber,
                Username, HostPublicKey, Authentication);
            if (existing is { HostPublicKey.Length: > 0 } &&
                (existing.Host != profile.Host || existing.Port != profile.Port) &&
                existing.HostPublicKey == profile.HostPublicKey)
                throw new ArgumentException("Adres veya port değişti. Bu hedef için açık anahtarı yeniden doğrulayın.");

            await store.SaveProfileAsync(profile, existing);
            SetProfile(existing, profile);
            Notice = "Cihaz profili kaydedildi.";
        }
        catch (ArgumentException exception)
        {
            Notice = exception.Message;
        }
        catch (ProfileConflictException)
        {
            Notice = "Profil başka bir pencerede değişti. Güncel kayıtları görmek için uygulamayı yeniden açın.";
        }
        catch (Exception exception) when (IsStorageError(exception) || exception is InvalidOperationException)
        {
            Notice = "Profil kaydedilemedi. Mevcut kayıtlar korundu.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task RunVersionAsync(EvidenceSource source)
    {
        if (IsBusy || source == EvidenceSource.SshClish && !CanRunSsh)
            return;
        var profile = SelectedProfile;
        using var cancellation = new CancellationTokenSource();
        queryCancellation = cancellation;
        IsBusy = true;
        SetResult(null, "");
        Notice = source == EvidenceSource.Sample
            ? "Örnek çıktı işleniyor."
            : "SSH sorgusu çalışıyor. Hedef " + profile!.Host + " · port " + profile.Port + ".";
        try
        {
            VersionRun run = await readVersion.RunAsync(profile, source, cancellation.Token,
                session: source == EvidenceSource.SshClish ? session : null);
            SetResult(run, source == EvidenceSource.Sample ? "Yerel örnek" : profile!.Name);
            History.Insert(0, RunRow.From(run));
            if (History.Count > 200)
                History.RemoveAt(History.Count - 1);
            Notice = RunRow.Detail(run);
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            Notice = "İşlem kaydı yazılamadı. Yerel veri dizinini kontrol edin.";
        }
        finally
        {
            queryCancellation = null;
            IsBusy = false;
            UpdateSessionState();
        }
    }

    public async Task<DiagnosticRun?> RunDiagnosticAsync()
    {
        if (SelectedProfile is not { } profile || !CanRunDiagnostic || DiagnosticRequiresExpert || SelectedDiagnostic?.Query is not { } query)
            return null;

        var operation = SelectedDiagnostic?.Operation ?? GaiaReadOperation.Version;
        using var cancellation = new CancellationTokenSource();
        queryCancellation = cancellation;
        IsBusy = true;
        Notice = profile.Host + " üzerinde " + query.Command + " çalışıyor.";
        try
        {
            var active = session;
            var output = active is not null
                ? await active.RunAsync(query, cancellation.Token)
                : await diagnostics.ReadAsync(profile, cancellation.Token, operation: operation);
            output = TroubleshootingCatalog.CleanOutput(output);
            Notice = string.IsNullOrWhiteSpace(output) ? "Komut çıktı üretmedi." : "Komut çıktısı alındı.";
            return RecordDiagnostic(profile, query.Command, string.IsNullOrWhiteSpace(output) ? "Çıktı yok" : "Çıktı alındı", output);
        }
        catch (GaiaReadException exception)
        {
            Notice = RunRow.IssueDetail(exception.Issue);
            return RecordDiagnostic(profile, query.Command, "Hata", Notice);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Notice = "Sorgu iptal edildi.";
            return RecordDiagnostic(profile, query.Command, "İptal edildi", "");
        }
        finally
        {
            queryCancellation = null;
            IsBusy = false;
            UpdateSessionState();
        }
    }

    public async Task ConnectAsync(SecureString password, ConfirmSshHost confirmHost)
    {
        if (!CanConnect || SelectedProfile is not { } profile)
            return;

        CloseSession();
        using var cancellation = new CancellationTokenSource();
        queryCancellation = cancellation;
        IsBusy = true;
        Notice = profile.Host + " için SSH oturumu açılıyor.";
        SshHostIdentity? approvedHost = null;
        IGaiaInteractiveSession? newSession = null;
        try
        {
            var approval = TrackApproval(confirmHost, identity => approvedHost = identity);
            newSession = profile.Authentication == SshAuthentication.Password
                ? await diagnostics.OpenPasswordSessionAsync(profile, cancellation.Token, password, approval)
                : await diagnostics.OpenKeySessionAsync(profile, password, cancellation.Token);
            Notice = "Gaia Clish oturumu açıldı.";
            await RememberHostAsync(profile, approvedHost);
            if (!newSession.IsOpen)
                throw new GaiaReadException(RunIssue.SessionClosed);
            session = newSession;
            if (fileTransfer is not null)
            {
                transferProfile = approvedHost is null ? profile : profile with { HostPublicKey = approvedHost.PublicKey };
                transferCredential = password.Copy();
                transferCredential.MakeReadOnly();
                transferLifetime = new CancellationTokenSource();
            }
            session.Closed += OnSessionClosed;
            session.TerminalOutput += OnTerminalOutput;
            session.TerminalStateChanged += OnTerminalStateChanged;
            newSession = null;
            terminalTranscript.Clear().Append(session.InitialOutput);
            terminalTranscriptTrimmed = false;
            Change(nameof(HasTerminalTranscript));
            TerminalOpened?.Invoke(this, session.InitialOutput);
        }
        catch (GaiaReadException exception)
        {
            Notice = RunRow.IssueDetail(exception.Issue);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Notice = "Bağlantı iptal edildi.";
        }
        finally
        {
            newSession?.Dispose();
            queryCancellation = null;
            IsBusy = false;
            UpdateSessionState();
        }
    }

    public async Task ChangeShellAsync(GaiaShellMode mode)
    {
        if (session is not { } active || (mode == GaiaShellMode.Expert ? !CanEnterExpert : !CanReturnClish))
            return;
        using var cancellation = new CancellationTokenSource();
        queryCancellation = cancellation;
        IsBusy = true;
        Notice = mode == GaiaShellMode.Expert ? "Cihazın Expert yanıtı bekleniyor." : "Gaia Clish’e dönülüyor.";
        try
        {
            await active.ChangeModeAsync(mode, cancellation.Token);
        }
        catch (GaiaReadException exception)
        {
            Notice = RunRow.IssueDetail(exception.Issue);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Notice = "Kabuk değişimi iptal edildi.";
        }
        finally
        {
            queryCancellation = null;
            IsBusy = false;
            UpdateSessionState();
        }
    }

    public void Disconnect()
    {
        CloseSession();
        Notice = "SSH oturumu kapatıldı.";
    }

    private void OnSessionClosed(object? sender, EventArgs args) => dispatcher.BeginInvoke(() =>
    {
        if (!ReferenceEquals(session, sender))
            return;
        CloseSession();
        queryCancellation?.Cancel();
        Notice = "SSH oturumu kapandı. Yeniden bağlanabilirsiniz.";
    });

    private void OnTerminalOutput(object? sender, string output) => dispatcher.BeginInvoke(() =>
    {
        if (!ReferenceEquals(session, sender))
            return;
        terminalTranscript.Append(output);
        if (terminalTranscript.Length > MaxTerminalTranscript)
        {
            int remove = terminalTranscript.Length - MaxTerminalTranscript;
            int searchEnd = Math.Min(terminalTranscript.Length, remove + 1024);
            while (remove < searchEnd && terminalTranscript[remove] != '\n')
                remove++;
            terminalTranscript.Remove(0, Math.Min(remove + 1, terminalTranscript.Length));
            terminalTranscriptTrimmed = true;
        }
        TerminalOutput?.Invoke(this, output);
    });

    private void OnTerminalStateChanged(object? sender, EventArgs args) => dispatcher.BeginInvoke(() =>
    {
        if (session is not { } active || !ReferenceEquals(active, sender))
            return;
        UpdateSessionState();
        if (active.ExpertPasswordPending)
            Notice = "Expert parolasını terminalde yazıp Enter’a bas.";
        else if (active.TerminalReady && !IsBusy)
            Notice = active.Mode == GaiaShellMode.Expert ? "Expert istemi hazır." : "Gaia Clish istemi hazır.";
    });

    public async Task SendTerminalInputAsync(string input)
    {
        if (CanSendTerminalInput && session is { } active)
        {
            try { await active.SendTerminalInputAsync(input); }
            catch (GaiaReadException exception) { Notice = RunRow.IssueDetail(exception.Issue); }
        }
    }

    public async Task<bool> RunTransferredCommandAsync(string command)
    {
        if (!CanRunTransferredCommand || SelectedProfile is not { } profile || session is not { } active)
            return false;

        recordingTerminalCommand = true;
        Change(nameof(CanRunTransferredCommand));
        Notice = "Komut terminalde çalışıyor.";
        try
        {
            var result = await active.RunTransferredCommandAsync(command);
            string status = result.End switch
            {
                TerminalCommandEnd.Interrupted => "Durduruldu",
                TerminalCommandEnd.SessionClosed => "Oturum kapandı",
                _ => string.IsNullOrWhiteSpace(result.Output) ? "Çıktı yok" : "Çıktı alındı"
            };
            LastTerminalCommandRun = RecordDiagnostic(profile, command, status, result.Output);
            Change(nameof(HasLastTerminalCommandRun));
            if (ReferenceEquals(session, active))
                Notice = "Komut kaydı açılmaya hazır.";
            return true;
        }
        catch (GaiaReadException exception)
        {
            Notice = RunRow.IssueDetail(exception.Issue);
            return false;
        }
        finally
        {
            recordingTerminalCommand = false;
            Change(nameof(CanRunTransferredCommand));
        }
    }

    public Task ResizeTerminalAsync(int columns, int rows) => session?.ResizeTerminalAsync(columns, rows) ?? Task.CompletedTask;

    internal async Task TransferFileAsync(GaiaTransferProtocol protocol, string remote, Stream local, bool upload,
        string? alternateUser, SshAuthentication alternateAuthentication, SecureString alternateCredential,
        IProgress<long> progress, CancellationToken cancellationToken)
    {
        if (!CanTransferFiles || transferProfile is not { } profile || transferCredential is not { } credential)
            throw new GaiaReadException(RunIssue.SessionClosed);
        if (alternateUser is not null)
            profile = (profile with { Username = alternateUser, Authentication = alternateAuthentication }).Validate();
        using var copy = (alternateUser is null ? credential : alternateCredential).Copy();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, transferLifetime!.Token);
        await fileTransfer!.TransferFileAsync(profile, copy, protocol, remote, local, upload, progress, linked.Token);
    }

    private void CloseSession()
    {
        if (session is not { } active)
            return;
        session = null;
        transferLifetime?.Cancel();
        transferLifetime?.Dispose();
        transferLifetime = null;
        transferCredential?.Dispose();
        transferCredential = null;
        transferProfile = null;
        active.Closed -= OnSessionClosed;
        active.TerminalOutput -= OnTerminalOutput;
        active.TerminalStateChanged -= OnTerminalStateChanged;
        active.Dispose();
        UpdateSessionState();
    }

    private void UpdateSessionState() =>
        Change(nameof(HasOpenSession), nameof(SessionStatus), nameof(CanEditProfile), nameof(CanConnect),
            nameof(CanRunSsh), nameof(CanRunDiagnostic), nameof(CanDisconnect), nameof(CanEnterExpert), nameof(CanReturnClish),
            nameof(IsTerminalReady), nameof(CanSendTerminalInput), nameof(DiagnosticActionHint), nameof(ExpertPasswordPending),
            nameof(InExpert), nameof(ShowEnterExpert), nameof(DiagnosticRequiresExpert), nameof(DiagnosticRunLabel),
            nameof(CanRunTransferredCommand), nameof(CanTransferFiles), nameof(TransferDevice));

    public void ShowStatus(string message) => Notice = message;

    internal string TerminalExportText() => (terminalTranscriptTrimmed ? "[Oturumun başındaki satırlar bellek sınırını aştığı için çıkarıldı.]\n" : "") +
        terminalTranscript.ToString();

    private DiagnosticRun RecordDiagnostic(DeviceProfile profile, string command, string status, string output)
    {
        var record = new DiagnosticRun(DateTimeOffset.UtcNow, profile.Id, profile.Name, profile.Host, profile.Port, command, status, output);
        DiagnosticRuns.Insert(0, record);
        if (DiagnosticRuns.Count > MaxDiagnosticRuns)
        {
            if (ReferenceEquals(LastTerminalCommandRun, DiagnosticRuns[^1]))
            {
                LastTerminalCommandRun = null;
                Change(nameof(HasLastTerminalCommandRun));
            }
            DiagnosticRuns.RemoveAt(DiagnosticRuns.Count - 1);
        }
        SelectedCommandRun = record;
        Change(nameof(HasDiagnosticRuns), nameof(PreviewRun), nameof(HasPreviewRun));
        return record;
    }

    public void CancelQuery()
    {
        if (!CanCancel)
            return;
        queryCancellation!.Cancel();
        Change(nameof(CanCancel));
        Notice = "Sorgu iptal ediliyor.";
    }

    private void SetResult(VersionRun? run, string target)
    {
        result = run;
        resultTarget = target;
        Change(nameof(EvidenceLabel), nameof(ResultStatus), nameof(ResultTarget), nameof(Release),
            nameof(Build), nameof(Kernel), nameof(Edition));
    }

    private void ReplaceProfiles(IEnumerable<DeviceProfile> profiles)
    {
        Profiles.Clear();
        foreach (var profile in profiles.OrderBy(profile => profile.Name, StringComparer.CurrentCultureIgnoreCase))
            Profiles.Add(profile);
        SelectedProfile = Profiles.FirstOrDefault();
    }

    private void SetHistory(IEnumerable<VersionRun> history)
    {
        History.Clear();
        foreach (var run in history.OrderByDescending(run => run.FinishedAtUtc))
            History.Add(RunRow.From(run));
    }

    private string Display(string? value) => value ?? (result?.Version is null ? "—" : "Bilinmiyor");

    private void SetEditor(ref string field, string value, [CallerMemberName] string property = "")
    {
        if (Set(ref field, value, property))
            Change(nameof(CanRunSsh), nameof(CanRunDiagnostic), nameof(CanConnect), nameof(TrustStatus));
    }

    private void SetFilter(ref string field, string value, [CallerMemberName] string property = "")
    {
        if (Set(ref field, value, property))
            RefreshDiagnostics();
    }

    private void RefreshDiagnostics()
    {
        var previous = SelectedDiagnostic;
        var visible = VisibleDiagnostics;
        Change(nameof(VisibleDiagnostics), nameof(DiagnosticCount));
        SelectedDiagnostic = previous is not null && visible.Contains(previous) ? previous : visible.FirstOrDefault();
    }

    private void SetProfile(DeviceProfile? previous, DeviceProfile profile)
    {
        int index = previous is null ? -1 : Profiles.IndexOf(previous);
        if (index < 0)
            Profiles.Add(profile);
        else
            Profiles[index] = profile;
        SelectedProfile = profile;
    }

    private static ConfirmSshHost? TrackApproval(ConfirmSshHost? confirm, Action<SshHostIdentity> onApproved) =>
        confirm is null ? null : async (identity, token) =>
        {
            if (!await confirm(identity, token))
                return false;
            onApproved(identity);
            return true;
        };

    private async Task RememberHostAsync(DeviceProfile profile, SshHostIdentity? identity)
    {
        if (identity is null)
            return;

        var trusted = (profile with { HostPublicKey = identity.PublicKey }).Validate();
        try
        {
            await store.SaveProfileAsync(trusted, profile);
            SetProfile(profile, trusted);
        }
        catch (Exception exception) when (IsStorageError(exception) || exception is ProfileConflictException)
        {
            Notice += " Cihaz parmak izi profile kaydedilemedi.";
        }
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string property = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        Change(property);
        return true;
    }

    private void Change(params string[] properties)
    {
        foreach (string property in properties)
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }

    private static bool IsStorageError(Exception exception) =>
        exception is IOException or InvalidDataException or UnauthorizedAccessException;
}

public sealed record RunRow(string Time, string Source, string Status, string Release)
{
    public static RunRow From(VersionRun run) => new(
        run.FinishedAtUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
        SourceLabel(run.Source), StatusLabel(run.Status), run.Version?.Release ?? "—");

    public static string SourceLabel(EvidenceSource source) =>
        source == EvidenceSource.Sample ? "Örnek veri" : "SSH / Gaia Clish";

    public static string StatusLabel(RunStatus status) => status switch
    {
        RunStatus.Complete => "Tamamlandı",
        RunStatus.Partial => "Kısmi sonuç",
        RunStatus.Unrecognized => "Çıktı tanınmadı",
        RunStatus.Cancelled => "İptal edildi",
        _ => "Başarısız"
    };

    public static string Detail(VersionRun run) => run.Issue != RunIssue.None
        ? IssueDetail(run.Issue)
        : run.Status == RunStatus.Complete && run.Source == EvidenceSource.Sample
            ? "Örnek çıktı ayrıştırıldı ve işlem geçmişine kaydedildi."
            : StatusLabel(run.Status);

    public static string IssueDetail(RunIssue issue) => issue switch
    {
        RunIssue.TrustRequired => "SSH sorgusu için doğrulanmış bir sunucu açık anahtarı kaydedin.",
        RunIssue.HostKeyRejected => "SSH sunucu anahtarı doğrulanamadı. Anahtarı güvenilir kanaldan kontrol edin.",
        RunIssue.HostKeyNotConfirmed => "Cihaz parmak izi onaylanmadı. Bağlantı durduruldu.",
        RunIssue.SessionClosed => "SSH oturumu kapandı. Devam etmek için yeniden bağlanın.",
        RunIssue.ShellPromptUnavailable => "SSH doğrulandı ancak Gaia Clish komut satırı açılmadı. Hesabın varsayılan kabuğunu kontrol edin.",
        RunIssue.ExpertPasswordRequired => "Bu komut için terminalde Expert’e geç.",
        RunIssue.ExpertAuthenticationFailed => "Cihaz Expert parolasını kabul etmedi. Expert geçişini yeniden deneyebilirsiniz.",
        RunIssue.ExpertAccessUnavailable => "Cihaz Expert kabuğunu açmadı. Terminaldeki cihaz yanıtını kontrol edin.",
        RunIssue.ExpertPromptUnavailable => "Cihazdan geçerli Expert istemi alınamadı. Terminaldeki cihaz yanıtını kontrol edin.",
        RunIssue.TerminalBusy => "Önce terminaldeki komutu tamamlayın veya Ctrl+C ile durdurun.",
        RunIssue.LocalPrivateKeyUnavailable => "Yerel SSH özel anahtarı açılamadı. Windows .ssh klasörünü ve anahtar parolasını kontrol edin.",
        RunIssue.SshNegotiationFailed => "SSH güvenlik ayarları uyuşmadı. Cihazın sunucu anahtarı ve etkin SSH algoritmalarını kontrol edin.",
        RunIssue.AuthenticationFailed => "SSH hesabı veya seçilen kimlik doğrulama yöntemi reddedildi.",
        RunIssue.PasswordMethodUnavailable => "Cihaz standart parola veya etkileşimli parola yöntemini sunmuyor.",
        RunIssue.AdditionalAuthenticationRequired => "Cihaz ikinci faktör veya farklı bir doğrulama yanıtı istiyor.",
        RunIssue.PasswordRequired => "SSH sorgusu için parolanızı girin.",
        RunIssue.ConnectionFailed => "SSH bağlantısı kurulamadı. Hedefi, portu ve bağlantı yolunu kontrol edin.",
        RunIssue.CommandRejected => "SSH bağlantısı kuruldu ancak Gaia Clish komutu reddedildi. Hesabın kabuğunu ve komut yetkisini kontrol edin.",
        RunIssue.OpenSshUnavailable => "Windows OpenSSH istemcisi bulunamadı.",
        RunIssue.TimedOut => "SSH sorgusu süre sınırına ulaştı.",
        RunIssue.OutputLimit => "SSH çıktısı izin verilen boyutu aştı.",
        _ => "SSH işlemi tamamlanamadı."
    };
}
