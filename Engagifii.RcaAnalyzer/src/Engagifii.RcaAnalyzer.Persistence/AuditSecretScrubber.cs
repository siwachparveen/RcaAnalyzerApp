using System.Text.RegularExpressions;
using Engagifii.RcaAnalyzer.Domain;

namespace Engagifii.RcaAnalyzer.Persistence;

/// <summary>Removes credential-like material from strings written to audit/logs.</summary>
public static class AuditSecretScrubber
{
    private static readonly Regex[] Patterns =
    [
        new(@"(?i)(client[_-]?secret|password|pwd|access_token|refresh_token|connectionstring|api[_-]?key)\s*[:=]\s*([^\s;,]+)", RegexOptions.Compiled),
        new(@"(?i)(Bearer\s+)[A-Za-z0-9\-._~+/]+=*", RegexOptions.Compiled),
        new(@"(?i)(AccountKey=)[^;]+", RegexOptions.Compiled),
        new(@"(?i)(SharedAccessSignature=)[^;]+", RegexOptions.Compiled)
    ];

    public static string? Scrub(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        var redacted = SecretRedactor.Redact(value);
        foreach (var pattern in Patterns)
        {
            redacted = pattern.Replace(redacted, m =>
                m.Groups.Count > 2
                    ? $"{m.Groups[1].Value}[REDACTED]"
                    : $"{m.Groups[1].Value}[REDACTED]");
        }

        return redacted;
    }
}
