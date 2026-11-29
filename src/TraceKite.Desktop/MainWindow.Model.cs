using System.IO;
using System.Net.Http;
using System.Windows;
using TraceKite.Application;
using TraceKite.Infrastructure;

namespace TraceKite.Desktop;

public partial class MainWindow
{
    private CancellationTokenSource? modelWork;

    private void OnUseOllama(object sender, RoutedEventArgs e) =>
        ModelEndpointInput.Text = "http://127.0.0.1:11434/v1/chat/completions";

    private void OnUseOpenAi(object sender, RoutedEventArgs e) =>
        ModelEndpointInput.Text = "https://api.openai.com/v1/chat/completions";

    private void OnModelEndpointChanged(object sender, RoutedEventArgs e) => ModelKeyInput?.Clear();

    private void OnReviewTerminal(object sender, RoutedEventArgs e) =>
        PrepareModelContext(viewModel.TerminalExportText(), "Terminal oturumu", tail: true);

    private void OnReviewStatus(object sender, RoutedEventArgs e) =>
        PrepareModelContext(viewModel.Notice, "Uygulamanın son durum mesajı", tail: false);

    private void OnReviewRecord(object sender, RoutedEventArgs e)
    {
        var run = CurrentCommandRecord();
        if (run is null) return;
        var input = CommandRecordsTab.IsSelected ? CommandRecordOutput : DiagnosticPreviewOutput;
        string output = input.SelectionLength > 0 ? input.SelectedText : run.Output;
        if (string.IsNullOrWhiteSpace(output)) output = run.Status;
        PrepareModelContext($"{run.Command}\n\n{output}", run.Command, tail: false);
    }

    private void PrepareModelContext(string text, string source, bool tail)
    {
        ModelTab.IsSelected = true;
        if (modelWork is not null) return;
        text = TroubleshootingCatalog.CleanOutput(text);
        const int limit = ModelReviewClient.MaxContextLength;
        bool excerpt = text.Length > limit;
        if (excerpt)
            text = tail
                ? text[(text.Length - limit + (char.IsLowSurrogate(text[^limit]) ? 1 : 0))..]
                : text[..(limit - (char.IsHighSurrogate(text[limit - 1]) ? 1 : 0))];
        ModelContextInput.Text = text;
        ModelContextStatus.Text = excerpt ? $"{source} · {limit:N0} karakterlik kesit" : source;
        ModelQuestionInput.Focus();
    }

    private async void OnSendModelRequest(object sender, RoutedEventArgs e)
    {
        if (modelWork is not null) return;
        string model = ModelNameInput.Text.Trim();
        string question = ModelQuestionInput.Text.Trim();
        string context = ModelContextInput.Text;
        using var key = ModelKeyInput.SecurePassword;
        using var cancellation = new CancellationTokenSource();
        modelWork = cancellation;
        ModelSettingsPanel.IsEnabled = ModelQuestionInput.IsEnabled = ModelContextInput.IsEnabled = SendModelRequestButton.IsEnabled = false;
        CancelModelRequestButton.Visibility = Visibility.Visible;
        ModelResponseOutput.Clear();
        try
        {
            var endpoint = ModelReviewClient.ValidateEndpoint(ModelEndpointInput.Text);
            ModelResponseStatus.Text = $"{endpoint.Authority} · Yanıt bekleniyor…";
            ModelResponseOutput.Text = TroubleshootingCatalog.CleanOutput(
                await ModelReviewClient.AskAsync(endpoint, model, key, question, context, cancellation.Token));
            ModelResponseStatus.Text = $"{model} · {endpoint.Authority}";
        }
        catch (OperationCanceledException) { ModelResponseStatus.Text = "Model isteği iptal edildi."; }
        catch (HttpRequestException) { ModelResponseStatus.Text = "Model sunucusuna ulaşılamadı. Adresi, ağ erişimini ve TLS sertifikasını kontrol edin."; }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or InvalidOperationException or TimeoutException)
        {
            ModelResponseStatus.Text = exception.Message;
        }
        catch (IOException) { ModelResponseStatus.Text = "Model yanıtı bağlantı kesildiği için okunamadı."; }
        finally
        {
            modelWork = null;
            ModelSettingsPanel.IsEnabled = ModelQuestionInput.IsEnabled = ModelContextInput.IsEnabled = SendModelRequestButton.IsEnabled = true;
            CancelModelRequestButton.Visibility = Visibility.Collapsed;
            CompletePendingClose();
        }
    }

    private void OnCancelModelRequest(object sender, RoutedEventArgs e) => modelWork?.Cancel();
}
