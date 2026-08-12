namespace Engagifii.RcaAnalyzer.Domain;

public static class SecretRedactor
{
    private static readonly string[] SensitiveKeyFragments =
    [
        "instrumentationkey",
        "connectionstring",
        "password",
        "secret",
        "token",
        "apikey",
        "api-key",
        "sharedaccesskey",
        "accountkey",
        "clientsecret"
    ];

    public static string Redact(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (LooksLikeSecret(value))
        {
            return "[REDACTED]";
        }

        return value;
    }

    public static string RedactSetting(string key, string? value)
    {
        if (SensitiveKeyFragments.Any(f => key.Contains(f, StringComparison.OrdinalIgnoreCase)))
        {
            return "[REDACTED]";
        }

        return Redact(value);
    }

    public static bool LooksLikeSecret(string value)
    {
        if (value.Contains("InstrumentationKey=", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("SharedAccessKey=", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("AccountKey=", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("ClientSecret", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // GUID-like IK alone is not printed by callers; treat long opaque strings carefully.
        return false;
    }
}
