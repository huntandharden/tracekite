using System.Text;
using System.Text.RegularExpressions;
using Renci.SshNet;
using Renci.SshNet.Common;
using TraceKite.Application;
using TraceKite.Domain;

namespace TraceKite.Infrastructure;

internal sealed partial class SshPasswordAttempt
{
    private int submitted;
    private int requiresAnotherFactor;

    public RunIssue Issue => Volatile.Read(ref requiresAnotherFactor) != 0
        ? RunIssue.AdditionalAuthenticationRequired
        : Volatile.Read(ref submitted) != 0 ? RunIssue.AuthenticationFailed : RunIssue.PasswordMethodUnavailable;

    public PasswordAuthenticationMethod CreatePasswordMethod(string username, byte[] credential) =>
        new SinglePasswordMethod(username, credential, this);

    public KeyboardInteractiveAuthenticationMethod CreateInteractiveMethod(string username, byte[] credential)
    {
        var method = new KeyboardInteractiveAuthenticationMethod(username);
        method.AuthenticationPrompt += (_, eventArgs) =>
        {
            var prompts = eventArgs.Prompts.ToArray();
            if (prompts.Length == 0)
                return;
            if (prompts.Length != 1 || !IsPasswordPrompt(prompts[0].Request, prompts[0].IsEchoed))
            {
                Volatile.Write(ref requiresAnotherFactor, 1);
                throw new GaiaReadException(RunIssue.AdditionalAuthenticationRequired);
            }
            StartSubmission();
            prompts[0].Response = Encoding.UTF8.GetString(credential);
        };
        return method;
    }

    internal static bool IsPasswordPrompt(string request, bool isEchoed) =>
        !isEchoed && PasswordPrompt().IsMatch(request.Trim());

    private void StartSubmission()
    {
        if (Interlocked.Exchange(ref submitted, 1) != 0)
            throw new GaiaReadException(RunIssue.AuthenticationFailed);
    }

    [GeneratedRegex(@"\A(?:(?:enter +)?(?:your +|ldap +|radius +)?password|password +for +[^:\r\n]+|[^:\r\n]+['’]s +password|parola|şifre)\s*:?\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PasswordPrompt();

    private sealed class SinglePasswordMethod(string username, byte[] credential, SshPasswordAttempt attempt)
        : PasswordAuthenticationMethod(username, credential)
    {
        public override AuthenticationResult Authenticate(Session session)
        {
            attempt.StartSubmission();
            var result = base.Authenticate(session);
            if (result == AuthenticationResult.PartialSuccess)
            {
                Volatile.Write(ref attempt.requiresAnotherFactor, 1);
                throw new GaiaReadException(RunIssue.AdditionalAuthenticationRequired);
            }
            return result;
        }
    }
}
