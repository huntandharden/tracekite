using System.Windows;
using System.Windows.Controls;
using TraceKite.Application;

namespace TraceKite.Desktop;

public partial class MainWindow
{
    private TriageWorkflow? guidedFlow;
    private TriageStep? guidedStep;
    private DiagnosticRun? guidedResult;
    private DiagnosticRun? guidedBaseline;
    private bool guidedManual;
    private bool guidedRunning;
    private string? guidedConclusion;
    private bool resumeGuidedOnConnect;
    private readonly Stack<(TriageStep Step, DiagnosticRun? Result, DiagnosticRun? Baseline, bool Manual)> guidedHistory = new();

    private void OnGuidedFlowChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GuidedFlowPicker.SelectedItem is not TriageWorkflow selected) return;
        guidedFlow = selected;
        viewModel.SelectedTopic = TroubleshootingTopic.All.First(topic => topic.Name == selected.Topic);
        viewModel.CatalogSearch = "";
        viewModel.CatalogMode = CatalogShell.Tümü;
        ResetGuided();
    }

    private void ResetGuided()
    {
        guidedStep = guidedFlow?.Steps[0];
        guidedConclusion = null;
        guidedHistory.Clear();
        ClearGuidedEvidence();
        RenderGuided();
    }

    private void ClearGuidedEvidence()
    {
        guidedResult = null;
        guidedBaseline = null;
        guidedManual = false;
        GuidedEvidence.IsExpanded = false;
    }

    private async void OnGuidedRun(object sender, RoutedEventArgs e)
    {
        if (guidedRunning || guidedConclusion is not null || guidedStep?.EntryId is not { } id) return;
        if (!viewModel.HasOpenSession)
        {
            resumeGuidedOnConnect = true;
            ConnectionTab.IsSelected = true;
            return;
        }
        viewModel.SelectedDiagnostic = TroubleshootingCatalog.Entries.First(entry => entry.Id == id);
        if (viewModel.DiagnosticRequiresExpert)
        {
            TerminalTab.IsSelected = true;
            await ChangeShellAsync(GaiaShellMode.Expert);
            return;
        }
        if (!viewModel.CanRunDiagnostic) return;
        if (guidedStep.CompareSamples && guidedBaseline is null && guidedResult?.Status == "Çıktı alındı")
            guidedBaseline = guidedResult;
        guidedManual = false;
        guidedRunning = true;
        RenderGuided();
        try { guidedResult = await viewModel.RunDiagnosticAsync(); }
        finally { guidedRunning = false; }
        GuidedEvidence.IsExpanded = guidedResult is not null;
        RenderGuided();
    }

    private void OnGuidedManual(object sender, RoutedEventArgs e) { guidedManual = true; RenderGuided(); }

    private void OnGuidedPrevious(object sender, RoutedEventArgs e)
    {
        if (guidedRunning || !guidedHistory.TryPop(out var previous)) return;
        (guidedStep, guidedResult, guidedBaseline, guidedManual) = previous;
        guidedConclusion = null;
        RenderGuided();
    }

    private void RenderGuided()
    {
        if (GuidedCheckPanel is null) return;
        GuidedCheckPanel.Visibility = guidedStep is null ? Visibility.Collapsed : Visibility.Visible;
        GuidedFlowPicker.IsEnabled = !guidedRunning;
        if (guidedStep is not { } current) return;

        bool complete = guidedConclusion is not null;
        bool hasOutput = guidedResult?.Status == "Çıktı alındı";
        bool needsSample = current.CompareSamples && hasOutput && guidedBaseline is null;
        var entry = current.EntryId is { } id ? TroubleshootingCatalog.Entries.First(item => item.Id == id) : null;
        bool expert = entry?.ShellMode == GaiaShellMode.Expert && viewModel.HasOpenSession && !viewModel.InExpert;
        GuidedCheckTitle.Text = complete ? "Sonraki işlem" : $"Kontrol {guidedHistory.Count + 1} · {current.Title}";
        GuidedInstruction.Text = guidedConclusion ?? current.Instruction;
        GuidedRunButton.Visibility = complete || entry is null ? Visibility.Collapsed : Visibility.Visible;
        GuidedRunButton.Content = guidedRunning ? "Kontrol çalışıyor…" : !viewModel.HasOpenSession ? "Cihaz Seç" :
            expert ? "Expert’e Geç" : needsSample ? "İkinci Örneği Al" : guidedResult is null ? "Kontrolü Çalıştır" : "Kontrolü Tekrarla";
        GuidedRunButton.IsEnabled = !guidedRunning && (!viewModel.HasOpenSession || (expert ? viewModel.CanEnterExpert : viewModel.CanRunSsh));
        GuidedManualButton.Visibility = complete || entry is null || guidedManual || hasOutput || guidedRunning
            ? Visibility.Collapsed : Visibility.Visible;
        GuidedPreviousButton.Visibility = guidedHistory.Count == 0 || guidedRunning ? Visibility.Collapsed : Visibility.Visible;
        GuidedEvidence.Visibility = complete || guidedResult is null ? Visibility.Collapsed : Visibility.Visible;
        if (guidedResult is { } result)
        {
            GuidedEvidence.Header = $"{result.Status} · {result.DisplayTime}";
            string comparison = TriageEvidence.Compare(guidedBaseline, result);
            GuidedOutput.Text = (comparison.Length == 0 ? "" : comparison + "\n\n") +
                (guidedBaseline is null ? "" : $"İlk örnek · {guidedBaseline.DisplayTime}\n{guidedBaseline.Output}\n\n") +
                (result.Output.Length == 0 ? result.Status : result.Output);
        }
        GuidedOutcomes.Children.Clear();
        if (complete || guidedRunning || entry is not null && !(hasOutput && !needsSample) && !guidedManual) return;
        foreach (var outcome in current.Outcomes)
        {
            var button = new Button { Content = outcome.Label, Margin = new Thickness(0, 0, 5, 4) };
            button.Click += (_, _) =>
            {
                guidedHistory.Push((current, guidedResult, guidedBaseline, guidedManual));
                if (outcome.NextStep is { } next)
                {
                    guidedStep = guidedFlow!.Steps.First(item => item.Id == next);
                    ClearGuidedEvidence();
                }
                else guidedConclusion = outcome.Conclusion;
                RenderGuided();
            };
            GuidedOutcomes.Children.Add(button);
        }
    }
}
