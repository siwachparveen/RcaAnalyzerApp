namespace Engagifii.RcaAnalyzer.Web.Configuration;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>Sqlite | SqlServer</summary>
    public string Provider { get; set; } = "Sqlite";

    public string? ConnectionString { get; set; }

    /// <summary>When true, apply EF migrations on startup. Must be false in Production.</summary>
    public bool ApplyMigrationsOnStartup { get; set; } = true;
}

public sealed class DataProtectionOptions
{
    public const string SectionName = "DataProtection";

    /// <summary>Persistent file-system key ring (App Service /home/... or mounted disk).</summary>
    public string? KeysPath { get; set; }

    /// <summary>Optional Azure Blob URI for key ring (e.g. https://account.blob.core.windows.net/keys/keys.xml).</summary>
    public string? BlobUri { get; set; }

    /// <summary>Optional Key Vault key identifier used to protect the key ring.</summary>
    public string? KeyVaultKeyId { get; set; }
}

public static class AuthenticationModes
{
    public const string Development = "Development";
    public const string EntraId = "EntraId";

    public static bool IsEntra(string? mode) =>
        string.Equals(mode, EntraId, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mode, "Entra", StringComparison.OrdinalIgnoreCase);

    public static bool IsDevelopment(string? mode) =>
        string.Equals(mode, Development, StringComparison.OrdinalIgnoreCase);

    public static string Normalize(string? mode) =>
        IsEntra(mode) ? EntraId :
        IsDevelopment(mode) ? Development :
        mode?.Trim() ?? "";
}
