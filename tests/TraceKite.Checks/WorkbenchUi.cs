using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using TraceKite.Application;
using TraceKite.Desktop;
using TraceKite.Domain;
using TraceKite.Infrastructure;

namespace TraceKite.Checks;

internal static partial class Program
{
    private static void CheckWorkbenchUi(string output)
    {
        Directory.CreateDirectory(output);
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var app = new App();
        app.InitializeComponent();
        var data = Path.Combine(output, Guid.NewGuid().ToString("N"));
        var store = new JsonWorkspaceStore(data);
        var profile = DeviceProfile.Create(Guid.NewGuid(), "Gaia laboratuvarı", "gaia.example", 22, "operator", PublicKey(), SshAuthentication.Password);
        PumpUntil(store.SaveProfileAsync(profile, null, default));
        var reader = new FixtureReader();
        var workspace = new WorkspaceViewModel(store, new ReadGaiaVersion(reader, store), reader, new FixtureTransfer());
        var window = new WorkbenchWindow(workspace, data);
        window.Show();
        try
        {
            PumpUntil(WaitUntilAsync(() => window.IsReady, () => "The workbench renderer did not become ready."));
            nint handle = new WindowInteropHelper(window).Handle;
            var maximize = Find<Button>(window, "MaximizeControl");
            Assert(HitTest(handle, window.PointToScreen(new Point(95, 18))) == 2 &&
                HitTest(handle, maximize.PointToScreen(new Point(15, 16))) == 1 &&
                HitTest(handle, window.PointToScreen(new Point(2, 130))) == 10,
                "The new shell exposes a native draggable caption, clickable controls and a resize edge.");
            maximize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(WaitUntilAsync(() => window.WindowState == WindowState.Maximized, () => "The workbench did not maximize."));
            maximize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(WaitUntilAsync(() => window.WindowState == WindowState.Normal, () => "The workbench did not restore."));
            Assert(!WorkbenchRequest.TryParse("[1]", out _) &&
                !WorkbenchRequest.TryParse("{\"op\":[]}", out _) &&
                !WorkbenchRequest.TryParse(new string('x', 1_700_001), out _),
                "Malformed and oversized interface messages are rejected.");
            var renderer = Find<WebView2>(window, "Renderer").CoreWebView2;
            Assert(renderer.Settings.AreHostObjectsAllowed == false && !renderer.Settings.AreDevToolsEnabled &&
                !renderer.Settings.IsPasswordAutosaveEnabled, "Unrestricted host access, DevTools and password saving are disabled.");

            string Run(string script)
            {
                var execution = renderer.ExecuteScriptAsync(script);
                PumpUntil(execution);
                return execution.Result;
            }
            void WaitFor(string expression) => PumpUntil(WaitUntilAsync(() => Run(expression) == "true", () => expression));
            void Click(string selector) => Run($"document.querySelector({JsonSerializer.Serialize(selector)}).click(); true");
            void Language(string language) => Run($"document.querySelector('#ui-language').value={JsonSerializer.Serialize(language)};" +
                "document.querySelector('#ui-language').dispatchEvent(new Event('change'));");
            void Screen(string name)
            {
                using var screenshot = File.Create(Path.Combine(output, name + ".png"));
                PumpUntil(renderer.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, screenshot));
            }
            void ScreenBoth(string name)
            {
                Screen(name + "-tr");
                Language("en");
                WaitFor("document.documentElement.lang === 'en'");
                Screen(name + "-en");
                Language("tr");
                WaitFor("document.documentElement.lang === 'tr'");
            }

            string version = typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
            Assert(version == "1.0", "The first public release presents version 1.0.");
            WaitFor($"document.querySelector('#app-version').textContent.includes({JsonSerializer.Serialize(version)})");
            WaitFor("document.querySelector('#terminal .xterm') !== null");
            WaitFor("document.images[0].complete && document.images[0].naturalWidth === 256");
            Screen("terminal");
            Click(".rail [data-nav='help']");
            WaitFor("!document.querySelector('[data-view=help]').hidden");
            Screen("yardim");
            Click(".rail [data-nav='about']");
            WaitFor("!document.querySelector('[data-view=about]').hidden");
            Screen("hakkinda");
            Language("en");
            WaitFor("document.documentElement.lang === 'en' && document.querySelector('#about-title').textContent === 'About.' && document.querySelector('#app-version').textContent === 'Version 1.0'");
            Assert(new UiPreferences(data).Language == "en", "English is stored for the next launch.");
            Screen("about-en");
            Click(".rail [data-nav='help']");
            WaitFor("!document.querySelector('[data-view=help]').hidden && document.querySelector('[data-view=help]').textContent.includes('Troubleshoot by symptom')");
            Screen("help-en");
            Assert(Run("""
                catalog.workflows.length === 52 && catalog.workflows.every(flow => {
                  const words = englishTriage[flow.id];
                  return words?.[0]?.length && words?.[1]?.length && flow.steps.every(step => {
                    const localized = words[2][step.id];
                    return localized?.[0]?.length && localized[1]?.length && localized[2].length === step.outcomes.length &&
                      step.outcomes.every((outcome, index) => localized[2][index][0]?.length &&
                        Boolean(outcome.conclusion) === Boolean(localized[2][index][1]));
                  });
                })
                """) == "true", "All 52 workflows have English titles, instructions, branch labels and final actions.");
            Language("tr");
            WaitFor("document.documentElement.lang === 'tr' && document.querySelector('#help-title').textContent === 'Yardım.'");

            Click(".rail [data-nav='catalog']");
            WaitFor("document.querySelectorAll('#triage-flows button').length >= 52 && !document.querySelector('#catalog-tools').open");
            Click("#triage-symptoms > summary");
            WaitFor("!document.querySelector('#triage-symptoms').open");
            Click("#triage-symptoms > summary");
            Run("document.querySelector('#triage-search').value='buyuk paket vpn'; document.querySelector('#triage-search').dispatchEvent(new Event('input'));");
            WaitFor("document.querySelector('[data-workflow=vpn-pmtu]').closest('details').open && !document.querySelector('[data-workflow=link]')");
            Click("[data-workflow='vpn-pmtu']");
            WaitFor("document.querySelector('#triage-step-title').textContent.includes('paket boyutuna') && document.querySelector('#triage-run').hidden && !document.querySelector('#triage-observations').hidden");
            Click("#triage-outcomes button:first-child");
            WaitFor("document.querySelector('#triage-step-title').textContent.includes('yol MTU’sunu')");
            Screen("vpn-mtu");
            Language("en");
            WaitFor("document.querySelector('#triage-step-title').textContent.includes('Compare path MTU') && document.querySelector('#triage-history').children.length === 1");
            Screen("vpn-mtu-en");
            Language("tr");
            WaitFor("document.querySelector('#triage-step-title').textContent.includes('yol MTU’sunu')");
            Click("#triage-outcomes button:first-child");
            WaitFor("document.querySelector('#triage-step-title').textContent === 'Sonraki işlem' && document.querySelector('#triage-history').children.length === 2");
            Click("#triage-references > summary");
            Click("#triage-reference-list button:first-child");
            WaitFor("document.querySelector('#catalog-tools').open && document.querySelector('#catalog-detail').textContent.includes('Path MTU Discovery')");
            Run("document.querySelector('#triage-search').value='eşleşmeyen-fixture'; document.querySelector('#triage-search').dispatchEvent(new Event('input'));");
            WaitFor("document.querySelector('#triage-count').textContent.startsWith('0 eşleşme') && document.querySelector('#triage-title').textContent.includes('büyük aktarım')");
            Run("document.querySelector('#triage-search').value=''; document.querySelector('#triage-search').dispatchEvent(new Event('input'));");
            Click("[data-group='Küme ve VPN'] > summary");
            Click("[data-workflow='vpn']");
            WaitFor("!document.querySelector('#triage-community').hidden");
            Click("#triage-community > summary");
            Click("[data-case='vpn-invalid-id'] > summary");
            WaitFor("document.querySelector('[data-case=vpn-invalid-id]').open && document.querySelector('#triage-cases').textContent.includes('şifreleme alanı uyuşmazlığını')");
            Click("#triage-symptoms > summary");
            WaitFor("document.querySelector('[data-case=vpn-invalid-id]').open && !document.querySelector('#triage-symptoms').open");
            Click("#triage-symptoms > summary");
            Screen("benzer-vakalar");
            Click(".rail [data-nav='updates']");
            WaitFor("!document.querySelector('[data-view=updates]').hidden && document.querySelector('#guide-revision').textContent.includes('10 vaka')");
            WaitFor("!document.querySelector('#update-checksum').disabled && !document.querySelector('#update-install').disabled");
            Assert(Run("document.querySelector('#update-restart').hidden") == "true", "Updates starts with no pending restart.");
            Click("#update-install");
            WaitFor("document.querySelector('#update-notice').textContent.includes('Önce SHA-256 dosyasını seç')");
            Run("document.querySelector('#update-hash').value='SHA-256: geçersiz';");
            Click("#update-install");
            WaitFor("document.querySelector('#update-notice').textContent.includes('SHA-256 değeri okunamadı')");
            Run("document.querySelector('#update-hash').value='a'.repeat(64); document.querySelector('#update-hash').dispatchEvent(new Event('input'));");
            WaitFor("!document.querySelector('#update-install').disabled && document.querySelector('#update-version').textContent.includes('Çalışan sürüm')");
            Screen("guncellemeler");
            Click(".rail [data-nav='catalog']");
            Click("[data-group='CPU ve performans'] > summary");
            Click("[data-workflow='slow']");
            Click("#catalog-tools > summary");
            Run("document.querySelector('#catalog-search').value='CoreXL Dynamic Balancing durumu'; document.querySelector('#catalog-search').dispatchEvent(new Event('input'));");
            WaitFor("document.querySelector('#catalog-detail').textContent.includes('show dynamic-balancing state')");
            Assert(Run("!document.querySelector('#catalog-detail').textContent.includes('Max Power') && !document.querySelector('#catalog-version')") == "true",
                "Performance entries are discoverable under the related topic with no source filter or attribution in the task UI.");
            Click("[data-workflow='link']");
            WaitFor("!document.querySelector('#triage-connect').hidden && document.querySelector('#triage-step-title').textContent.includes('Arayüz')");
            Click("#triage-connect");
            WaitFor("!document.querySelector('#connect').disabled");
            Run("document.querySelector('#ssh-secret').value = 'fixture-only'; document.querySelector('#connect').click();");
            WaitFor("document.querySelector('#live-mode').textContent === 'Clish' && !document.querySelector('[data-view=catalog]').hidden");
            Click(".rail [data-nav='terminal']");
            WaitFor("document.activeElement?.classList.contains('xterm-helper-textarea')");
            Run("document.querySelector('#ui-language').focus();");
            Language("en");
            WaitFor("document.documentElement.lang === 'en' && document.activeElement?.id === 'ui-language'");
            Assert(workspace.HasOpenSession && reader.OpenCount == 1, "Changing language preserves the existing SSH session.");
            Click(".rail [data-nav='catalog']");
            WaitFor("document.querySelector('#triage-run').textContent === 'Run Check'");
            Language("tr");
            WaitFor("document.documentElement.lang === 'tr'");
            Click(".rail [data-nav='updates']");
            WaitFor("document.querySelector('#update-install').disabled && !document.querySelector('#update-lock').hidden");
            Click(".rail [data-nav='catalog']");
            Assert(reader.OpenCount == 1 && workspace.HasOpenSession, "Password-based connection reaches the existing SSH backend.");
            Assert(workspace.DiagnosticRuns.Count == 0, "Selecting a symptom and connecting do not execute any checks.");
            Click("#triage-run");
            WaitFor("document.querySelector('#triage-output').textContent.includes('eth0: link up') && !document.querySelector('#triage-observations').hidden");
            Screen("sorun-giderme");
            Click("#triage-outcomes button:first-child");
            WaitFor("document.querySelector('#triage-step-title').textContent.includes('Hedefe giden rota')");
            Assert(workspace.DiagnosticRuns.Count == 1, "Choosing a finding does not automatically run the next check.");
            Click("#triage-run");
            WaitFor("document.querySelector('#triage-output').textContent.includes('default via')");
            Click("#triage-outcomes button:first-child");
            WaitFor("document.querySelector('#triage-step-title').textContent === 'Sonraki işlem' && document.querySelector('#triage-history').children.length === 2");
            Screen("sonuc");
            Click("#triage-undo");
            WaitFor("document.querySelector('#triage-step-title').textContent.includes('Hedefe giden rota') && document.querySelector('#triage-output').textContent.includes('default via')");
            Assert(workspace.DiagnosticRuns.Any(run => run.Command == "show route"), "Guided results reach command records.");

            Click("[data-group='Portlar, VLAN ve kuyruklar'] > summary");
            Click("[data-workflow='loss']");
            WaitFor("document.querySelector('#triage-run').textContent.includes('Expert')");
            Click("#triage-run");
            WaitFor("document.querySelector('#prompt-state').textContent.includes('parola')");
            Run("""
                const surface = document.querySelector('#terminal');
                const transfer = new DataTransfer();
                transfer.setData('text/plain', 'fixture-expert-only');
                surface.dispatchEvent(new ClipboardEvent('paste', {clipboardData: transfer, bubbles:true, cancelable:true}));
                const input = document.querySelector('.xterm-helper-textarea');
                input.focus();
                input.dispatchEvent(new KeyboardEvent('keydown', {key:'Enter', code:'Enter', keyCode:13, bubbles:true}));
                """);
            WaitFor("document.querySelector('#live-mode').textContent === 'Expert'");
            Assert(!workspace.TerminalExportText().Contains("fixture-expert-only"), "Expert input is absent from the exported transcripts.");
            Click("#triage-back");
            Click("#triage-run");
            WaitFor("document.querySelector('#triage-run').textContent === 'İkinci Örneği Al' && document.querySelector('#triage-observations').hidden");
            Click("#triage-run");
            WaitFor("!document.querySelector('#triage-baseline').hidden && !document.querySelector('#triage-observations').hidden");
            WaitFor("document.querySelector('#triage-delta').textContent.includes('RX-DRP +3')");
            Assert(workspace.DiagnosticRuns.Count(run => run.Command == "netstat -ni") == 2, "The counter comparison captures two explicit samples.");
            Click("#catalog-tools > summary");
            Run("document.querySelector('#catalog-topic').selectedIndex=0; document.querySelector('#catalog-shell').value='Expert'; document.querySelector('#catalog-shell').dispatchEvent(new Event('change')); document.querySelector('#catalog-search').value='BPDU gözlemi'; document.querySelector('#catalog-search').dispatchEvent(new Event('input'));");
            WaitFor("document.querySelector('#catalog-detail').textContent.includes('tcpdump')");
            Click("#catalog-stage");
            WaitFor("document.querySelector('#staged-run').disabled && document.querySelector('#staged-mode').textContent.includes('yer tutucuları')");
            Click("#staged-close");

            Click(".rail [data-nav='catalog']");
            Run("document.querySelector('#catalog-search').value='';");
            Run("document.querySelector('#catalog-shell').value='Clish'; document.querySelector('#catalog-shell').dispatchEvent(new Event('change'));");
            Click("#catalog-stage");
            WaitFor("!document.querySelector('#staged').hidden && document.querySelector('#staged-run').disabled");
            Click("#clish");
            WaitFor("!document.querySelector('#staged-run').disabled");
            Run("document.querySelector('#staged-command').value='show route'; document.querySelector('#staged-run').click();");
            WaitFor("!document.querySelector('#last-record').hidden");
            ScreenBoth("gaia-terminal");
            Click("#last-record");
            WaitFor("document.querySelector('#record-output').textContent.includes('192.0.2.0/24 is directly connected')");
            ScreenBoth("command-records");
            Click("#record-review");
            WaitFor("!document.querySelector('[data-view=model]').hidden && document.querySelector('#model-context').value.includes('192.0.2.0/24 is directly connected')");
            Assert(Run("document.querySelector('#model-answer').textContent === ''") == "true", "Record review does not send model requests.");
            Screen("model");
            ScreenBoth("model-review");

            Click(".rail [data-nav='files']");
            Run("document.querySelector('#file-path').value='/var/log/fixture.pcap'; document.querySelector('#file-path').dispatchEvent(new Event('input'));");
            Click("[data-file='capture.remote']");
            WaitFor("document.querySelector('#packet-rows').textContent.includes('192.0.2.1')");
            Click("#packet-rows button");
            WaitFor("document.querySelector('#packet-detail').textContent.includes('49153 → 443 SYN')");
            Screen("dosyalar-pcap");
            ScreenBoth("files-pcap");

            string before = renderer.Source;
            bool blocked = false;
            renderer.NavigationStarting += (_, args) => { if (args.Uri != before) blocked = args.Cancel; };
            renderer.Navigate("https://tracekite-navigation-fixture.invalid/");
            PumpUntil(WaitUntilAsync(() => blocked, () => "The renderer did not reject an unexpected navigation."));
            Assert(renderer.Source == before, "Unexpected navigation preserves the local workbench page.");
            Console.WriteLine("PASS: WebView2 guided search and branches, linked catalog, password and Expert, records and remote capture.");
        }
        finally
        {
            window.Close();
            Assert(!workspace.HasOpenSession, "Closing the workbench releases the SSH session.");
            app.Shutdown();
        }
    }
}
