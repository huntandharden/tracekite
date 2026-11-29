using System.Text;
using System.Text.RegularExpressions;
using Renci.SshNet;
using Renci.SshNet.Common;
using TraceKite.Application;
using TraceKite.Domain;

namespace TraceKite.Infrastructure;

internal sealed partial class GaiaInteractiveSession : IGaiaInteractiveSession
{
    private const int MaxOutput = 128 * 1024;
    private readonly SshClient client;
    private readonly ShellStream shell;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly StringBuilder terminalTail = new();
    private TerminalCommandCapture? transferredCommand;
    private string clishPrompt = "";
    private string expertPrompt = "";
    private volatile bool terminalReady;
    private volatile bool expertPasswordPending;
    private bool expertCommandSent;
    private bool passwordSubmitted;
    private volatile GaiaShellMode mode;
    private int closed;
    private int disposed;

    private GaiaInteractiveSession(SshClient client, ShellStream shell)
    {
        this.client = client;
        this.shell = shell;
    }

    public event EventHandler? Closed;
    public event EventHandler<string>? TerminalOutput;
    public event EventHandler? TerminalStateChanged;
    public bool IsOpen => Volatile.Read(ref disposed) == 0 && Volatile.Read(ref closed) == 0 && shell.CanWrite && client.IsConnected;
    public GaiaShellMode Mode { get => mode; private set => mode = value; }
    public string InitialOutput { get; private set; } = "";
    public bool TerminalReady => IsOpen && terminalReady;
    public bool ExpertPasswordPending => IsOpen && expertPasswordPending;

    internal static async Task<GaiaInteractiveSession> OpenAsync(SshClient client, CancellationToken token)
    {
        GaiaInteractiveSession? session = null;
        try
        {
            var shell = client.CreateShellStream("xterm-256color", 100, 30, 0, 0, 4096);
            session = new GaiaInteractiveSession(client, shell);
            var initial = await session.ReceiveAsync(prompt => ClishPrompt().IsMatch(prompt) ||
                ExpertPrompt().IsMatch(prompt), TimeSpan.FromSeconds(12), token).ConfigureAwait(false);
            if (!ClishPrompt().IsMatch(initial.Prompt))
            {
                shell.WriteLine("clish");
                initial = await session.ReceiveAsync(prompt => ClishPrompt().IsMatch(prompt),
                    TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
            }
            session.clishPrompt = initial.Prompt;
            session.InitialOutput = WithPrompt(initial.Output, initial.Prompt);
            session.terminalReady = true;
            _ = Task.Run(session.PumpTerminalAsync);
            return session;
        }
        catch (GaiaReadException exception) when (exception.Issue == RunIssue.TimedOut)
        {
            session?.Dispose();
            throw new GaiaReadException(RunIssue.ShellPromptUnavailable);
        }
        catch (SshException)
        {
            session?.Dispose();
            throw new GaiaReadException(RunIssue.ShellPromptUnavailable);
        }
        catch
        {
            session?.Dispose();
            throw;
        }
    }

    public async Task SendTerminalInputAsync(string input)
    {
        if (input.Length is 0 or > 65_536)
            return;
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                WriteTerminalInput(input);
            }).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is SshException or IOException or ObjectDisposedException)
        {
            Dispose();
            throw new GaiaReadException(RunIssue.SessionClosed);
        }
        finally { gate.Release(); }
    }

    public async Task<TerminalCommandResult> RunTransferredCommandAsync(string command)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        if (command.Length >= 65_536 || command.Any(char.IsControl))
            throw new ArgumentException("Only a single terminal command line can be recorded.", nameof(command));

        var capture = new TerminalCommandCapture(command);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            EnsureReady();
            capture.StartPrompt = Mode == GaiaShellMode.Clish ? clishPrompt : expertPrompt;
            transferredCommand = capture;
            await Task.Run(() => WriteTerminalInput(command + "\r")).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is SshException or IOException or ObjectDisposedException)
        {
            Dispose();
        }
        finally { gate.Release(); }

        return await capture.Result.ConfigureAwait(false);
    }

    public async Task ResizeTerminalAsync(int columns, int rows)
    {
        if (columns is < 10 or > 500 || rows is < 3 or > 250)
            return;
        // Defer PTY resize until Expert authentication or a managed query has released the shell.
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                if (IsOpen && !expertPasswordPending && !expertCommandSent)
                    shell.ChangeWindowSize((uint)columns, (uint)rows, 0, 0);
            }).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is SshException or IOException or ObjectDisposedException) { }
        finally { gate.Release(); }
    }

    private async Task PumpTerminalAsync()
    {
        var buffer = new byte[8192];
        var decoder = Encoding.UTF8.GetDecoder();
        var characters = new char[Encoding.UTF8.GetMaxCharCount(buffer.Length)];
        try
        {
            while (IsOpen || shell.DataAvailable)
            {
                if (gate.Wait(0))
                {
                    try
                    {
                        for (int i = 0; i < 4 && shell.DataAvailable; i++)
                        {
                            int length = shell.Read(buffer, 0, buffer.Length);
                            if (length == 0)
                                break;
                            var output = new string(characters, 0, decoder.GetChars(buffer, 0, length, characters, 0));
                            AcceptTerminalOutput(output);
                        }
                    }
                    finally { gate.Release(); }
                }
                await Task.Delay(24).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is SshException or IOException or ObjectDisposedException) { }
        finally
        {
            Array.Clear(buffer);
            Array.Clear(characters);
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                transferredCommand?.Finish(null);
                transferredCommand = null;
            }
            finally { gate.Release(); }
            SignalClosed();
        }
    }

    private void WriteTerminalInput(string input)
    {
        EnsureOpen();
        if (terminalReady && !TerminalReply().IsMatch(input))
        {
            terminalTail.Clear();
            expertCommandSent = Mode == GaiaShellMode.Clish && input.Trim() == "expert";
            SetTerminalReady(false);
        }
        if (expertPasswordPending && input.IndexOfAny(['\r', '\n', '\u0003']) >= 0)
        {
            passwordSubmitted = true;
            terminalTail.Clear();
        }
        if (transferredCommand is { } capture && input.Contains('\u0003'))
            capture.Interrupted = true;
        shell.Write(input);
    }

    private void AcceptTerminalOutput(string output)
    {
        terminalTail.Append(output);
        if (terminalTail.Length > 4096)
            terminalTail.Remove(0, terminalTail.Length - 4096);
        var text = TroubleshootingCatalog.CleanOutput(terminalTail.ToString()).Replace('\r', '\n');
        int tailAt = text.LastIndexOf('\n') + 1;
        var tail = text[tailAt..].Trim();
        bool clish = tail == clishPrompt;
        bool expert = !clish && ExpertPrompt().IsMatch(tail);
        if ((clish || expert) && (!expertPasswordPending || tailAt > 0 && (passwordSubmitted || clish)))
        {
            // The remote PTY owns authentication. Never publish bytes from its password exchange.
            PublishTerminalOutput(expertPasswordPending ? "\r\n" + tail + " " : output);
            var completed = transferredCommand;
            transferredCommand = null;
            if (expert)
                expertPrompt = tail;
            expertCommandSent = false;
            passwordSubmitted = false;
            SetTerminalReady(true, clish ? GaiaShellMode.Clish : GaiaShellMode.Expert);
            terminalTail.Clear();
            completed?.Finish(tail);
        }
        else if (Mode == GaiaShellMode.Clish && !terminalReady && !expertPasswordPending &&
            ExpertPasswordPrompt().IsMatch(tail) &&
            (expertCommandSent || !UnqualifiedPasswordPrompt().IsMatch(tail) || HasExpertEcho(text[..tailAt])))
        {
            PublishTerminalOutput(output);
            expertPasswordPending = true;
            terminalTail.Clear();
            TerminalStateChanged?.Invoke(this, EventArgs.Empty);
        }
        else if (expertPasswordPending)
        {
            if (passwordSubmitted && ExpertPasswordPrompt().IsMatch(tail))
            {
                PublishTerminalOutput("\r\n" + tail + " ");
                passwordSubmitted = false;
                terminalTail.Clear();
                TerminalStateChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        else
        {
            PublishTerminalOutput(output);
        }
    }

    private void PublishTerminalOutput(string output)
    {
        transferredCommand?.Append(output);
        TerminalOutput?.Invoke(this, output);
    }

    private bool HasExpertEcho(string text) => text.Split('\n').Any(line =>
        line.Trim() == "expert" || line.Trim().StartsWith(clishPrompt, StringComparison.Ordinal) &&
        line.Trim()[clishPrompt.Length..].Trim() == "expert");

    private void SetTerminalReady(bool value, GaiaShellMode? detectedMode = null)
    {
        bool changed = terminalReady != value || value && expertPasswordPending || detectedMode is { } newMode && Mode != newMode;
        if (detectedMode is { } next)
            Mode = next;
        if (value)
            expertPasswordPending = false;
        terminalReady = value;
        if (changed)
            TerminalStateChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task<string> RunAsync(GaiaSessionQuery query, CancellationToken token) =>
        Task.Run(async () =>
        {
            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                EnsureReady();
                if (query.Mode == GaiaShellMode.Expert && Mode != GaiaShellMode.Expert)
                    throw new GaiaReadException(RunIssue.ExpertPasswordRequired);
                string currentPrompt = Mode == GaiaShellMode.Clish ? clishPrompt : expertPrompt;
                // Gaia can run a specific Clish query from Expert without leaving the authenticated Expert shell.
                string command = Mode == GaiaShellMode.Expert && query.Mode == GaiaShellMode.Clish
                    ? "clish -c '" + query.Command.Replace("'", "'\"'\"'") + "'"
                    : query.Command;
                EnsureOpen();
                shell.WriteLine(command);
                ReceiveResult result;
                try
                {
                    result = await ReceiveAsync(prompt => prompt == currentPrompt,
                        TimeSpan.FromSeconds(40), token, allowPager: true, streamToTerminal: true).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is OperationCanceledException ||
                    exception is GaiaReadException { Issue: RunIssue.TimedOut or RunIssue.OutputLimit })
                {
                    await InterruptAsync(currentPrompt).ConfigureAwait(false);
                    throw;
                }
                return WithoutEcho(result.Output, command);
            }
            catch (Exception exception) when (exception is SshException or IOException or ObjectDisposedException)
            {
                Dispose();
                throw new GaiaReadException(RunIssue.SessionClosed);
            }
            finally
            {
                gate.Release();
            }
        }, token);

    public Task ChangeModeAsync(GaiaShellMode mode, CancellationToken token) =>
        Task.Run(async () =>
        {
            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                EnsureReady();
                token.ThrowIfCancellationRequested();
                if (Mode != mode)
                    WriteTerminalInput(mode == GaiaShellMode.Expert ? "expert\r" : "exit\r");
            }
            catch (Exception exception) when (exception is SshException or IOException or ObjectDisposedException)
            {
                Dispose();
                throw new GaiaReadException(RunIssue.SessionClosed);
            }
            finally
            {
                gate.Release();
            }
        }, token);

    private static string WithPrompt(string output, string prompt) =>
        (output.Length == 0 ? "" : output.Replace("\n", "\r\n") + "\r\n") + prompt + " ";

    private async Task<ReceiveResult> ReceiveAsync(Func<string, bool> match, TimeSpan budget,
        CancellationToken token, bool allowPager = false, bool streamToTerminal = false)
    {
        using var timeout = new CancellationTokenSource(budget);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
        var bytes = new byte[4096];
        var decoder = Encoding.UTF8.GetDecoder();
        var chars = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];
        var text = new StringBuilder();
        int bytesRead = 0;
        try
        {
            while (true)
            {
                linked.Token.ThrowIfCancellationRequested();
                EnsureOpen();
                if (!shell.DataAvailable)
                {
                    await Task.Delay(35, linked.Token).ConfigureAwait(false);
                    continue;
                }
                int count = shell.Read(bytes, 0, bytes.Length);
                if (count == 0)
                    throw new GaiaReadException(RunIssue.SessionClosed);
                if ((bytesRead += count) > MaxOutput)
                    throw new GaiaReadException(RunIssue.OutputLimit);
                int decoded = decoder.GetChars(bytes, 0, count, chars, 0);
                if (streamToTerminal)
                    TerminalOutput?.Invoke(this, new string(chars, 0, decoded));
                text.Append(chars, 0, decoded);
                string safe = TroubleshootingCatalog.CleanOutput(text.ToString()).Replace("\r\n", "\n").Replace('\r', '\n');
                int tailAt = safe.LastIndexOf('\n') + 1;
                string tail = safe[tailAt..].Trim();
                if (match(tail))
                    return new ReceiveResult(safe[..tailAt].TrimEnd(), tail);
                if (allowPager && Pager().IsMatch(tail))
                {
                    text.Clear().Append(safe.AsSpan(0, tailAt));
                    shell.Write(" ");
                    shell.Flush();
                }
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            throw new GaiaReadException(RunIssue.TimedOut);
        }
        finally
        {
            Array.Clear(bytes);
            Array.Clear(chars);
            text.Clear();
        }
    }

    private async Task InterruptAsync(string prompt)
    {
        try
        {
            EnsureOpen();
            shell.Write("\u0003");
            shell.Flush();
            await ReceiveAsync(tail => tail == prompt, TimeSpan.FromSeconds(4), CancellationToken.None).ConfigureAwait(false);
            SetTerminalReady(true);
            TerminalOutput?.Invoke(this, "\r\n" + prompt + " ");
        }
        catch (Exception exception) when (exception is GaiaReadException or SshException or IOException or ObjectDisposedException)
        {
            Dispose();
        }
    }

    private void EnsureOpen()
    {
        if (!IsOpen)
            throw new GaiaReadException(RunIssue.SessionClosed);
    }

    private void EnsureReady()
    {
        EnsureOpen();
        if (!TerminalReady)
            throw new GaiaReadException(RunIssue.TerminalBusy);
    }

    private static string WithoutEcho(string text, string command)
    {
        int separator = text.IndexOf('\n');
        return separator >= 0 && text[..separator].Trim().EndsWith(command, StringComparison.Ordinal)
            ? text[(separator + 1)..].TrimEnd()
            : text.Trim() == command ? "" : text;
    }

    private void SignalClosed()
    {
        if (Interlocked.Exchange(ref closed, 1) == 0)
            Closed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
            return;
        try { shell.Dispose(); }
        finally
        {
            client.Dispose();
            SignalClosed();
        }
    }

    private sealed record ReceiveResult(string Output, string Prompt);

    private sealed class TerminalCommandCapture(string command)
    {
        private const int Limit = 256 * 1024;
        private readonly StringBuilder output = new();
        private readonly TaskCompletionSource<TerminalCommandResult> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool truncated;

        public Task<TerminalCommandResult> Result => completion.Task;
        public string StartPrompt { get; set; } = "";
        public bool Interrupted { get; set; }

        public void Append(string chunk)
        {
            int length = Math.Min(chunk.Length, Limit - output.Length);
            output.Append(chunk.AsSpan(0, length));
            truncated |= length < chunk.Length;
        }

        public void Finish(string? prompt)
        {
            string text = TroubleshootingCatalog.CleanOutput(output.ToString()).ReplaceLineEndings("\n").TrimEnd();
            int promptAt = text.LastIndexOf('\n') + 1;
            if (prompt is not null && text[promptAt..].Trim() == prompt)
                text = text[..promptAt].TrimEnd();
            int firstLineEnd = text.IndexOf('\n');
            string firstLine = (firstLineEnd < 0 ? text : text[..firstLineEnd]).Trim();
            string sentCommand = command.Trim();
            if (firstLine == sentCommand || (StartPrompt.Length > 0 && firstLine.StartsWith(StartPrompt, StringComparison.Ordinal) &&
                firstLine[StartPrompt.Length..].Trim() == sentCommand))
                text = firstLineEnd < 0 ? "" : text[(firstLineEnd + 1)..].TrimEnd();
            if (truncated)
                text += "\n[Çıktının devamı kayıt sınırını aştı.]";
            var end = prompt is null ? TerminalCommandEnd.SessionClosed
                : Interrupted ? TerminalCommandEnd.Interrupted : TerminalCommandEnd.PromptReturned;
            completion.TrySetResult(new TerminalCommandResult(text, end));
        }
    }

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._:/()@-]{0,127}>\z")]
    private static partial Regex ClishPrompt();
    [GeneratedRegex(@"\A(?:\[[A-Za-z0-9_.-]+@[^\]\r\n]{1,128}\][ \t]*[#$]|[A-Za-z0-9_.-]+@[A-Za-z0-9_.-]+(?::[^\r\n]{0,110})?[#$]|bash-\d+(?:\.\d+)*[#$])\z")]
    private static partial Regex ExpertPrompt();
    [GeneratedRegex(@"\A(?:(?:enter\s+(?:(?:your|the)\s+)?)?expert(?:\s+mode)?\s+password|password(?:\s+for\s+expert(?:\s+mode)?)?)[ \t]*:\z", RegexOptions.IgnoreCase)]
    private static partial Regex ExpertPasswordPrompt();
    [GeneratedRegex(@"\Apassword[ \t]*:\z", RegexOptions.IgnoreCase)]
    private static partial Regex UnqualifiedPasswordPrompt();
    [GeneratedRegex(@"\A(?:\x1b\[(?:[?>]?[0-9;]*[cnR]|[IO]))+\z")]
    private static partial Regex TerminalReply();
    [GeneratedRegex(@"\A(?:--+\s*more\s*--+|more:|\(more[^)]*\))\z", RegexOptions.IgnoreCase)]
    private static partial Regex Pager();
}
