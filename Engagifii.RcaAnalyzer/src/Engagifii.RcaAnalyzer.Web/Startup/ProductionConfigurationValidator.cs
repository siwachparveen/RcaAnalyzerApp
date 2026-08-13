using Engagifii.RcaAnalyzer.Web.Auth;
using Engagifii.RcaAnalyzer.Web.Configuration;
using Microsoft.Extensions.Options;

namespace Engagifii.RcaAnalyzer.Web.Startup;

public sealed class ProductionConfigurationValidator
{
    public static void ValidateAndThrow(IHostEnvironment env, IConfiguration configuration)
    {
        var errors = Validate(env, configuration).ToList();
        if (errors.Count == 0)
        {
            return;
        }

        throw new InvalidOperationException(
            "Production authentication is not configured." + Environment.NewLine +
            Environment.NewLine +
            "Configure Microsoft Entra ID / OIDC before starting" + Environment.NewLine +
            "the application in Production." + Environment.NewLine +
            Environment.NewLine +
            string.Join(Environment.NewLine, errors.Select(e => " - " + e)));
    }

    public static IReadOnlyList<string> Validate(IHostEnvironment env, IConfiguration configuration)
    {
        var errors = new List<string>();
        var authMode = AuthenticationModes.Normalize(configuration["Authentication:Mode"]);
        var db = configuration.GetSection(DatabaseOptions.SectionName).Get<DatabaseOptions>() ?? new DatabaseOptions();
        var dp = configuration.GetSection(DataProtectionOptions.SectionName).Get<DataProtectionOptions>() ?? new DataProtectionOptions();

        if (env.IsProduction())
        {
            if (AuthenticationModes.IsDevelopment(authMode) || string.IsNullOrWhiteSpace(authMode))
            {
                errors.Add("Authentication:Mode must be EntraId in Production (Development mode is forbidden).");
            }

            if (AuthenticationModes.IsEntra(authMode))
            {
                if (IsPlaceholder(configuration["AzureAd:TenantId"]))
                {
                    errors.Add("AzureAd:TenantId is required for Entra ID authentication.");
                }

                if (IsPlaceholder(configuration["AzureAd:ClientId"]))
                {
                    errors.Add("AzureAd:ClientId is required for Entra ID authentication.");
                }

                if (string.IsNullOrWhiteSpace(configuration["AzureAd:Instance"]))
                {
                    errors.Add("AzureAd:Instance is required for Entra ID authentication.");
                }

                // Confidential web app: authorization-code redemption requires a client credential.
                if (!HasEntraClientCredential(configuration))
                {
                    errors.Add(
                        "AzureAd client credential is required for confidential OIDC (ClientSecret, ClientCertificates, or KeyVault-backed certificate). TenantId + ClientId alone are not sufficient.");
                }
            }

            if (!string.Equals(db.Provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add("Database:Provider must be SqlServer in Production.");
            }

            if (string.IsNullOrWhiteSpace(db.ConnectionString) ||
                db.ConnectionString.Contains("REPLACE_", StringComparison.OrdinalIgnoreCase) ||
                db.ConnectionString.Contains("YOUR_", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add("Database:ConnectionString must be configured for Azure SQL (do not commit secrets).");
            }

            if (db.ApplyMigrationsOnStartup)
            {
                errors.Add("Database:ApplyMigrationsOnStartup must be false in Production.");
            }

            var hasPersistentKeys =
                !string.IsNullOrWhiteSpace(dp.KeysPath) ||
                !string.IsNullOrWhiteSpace(dp.BlobUri);
            if (!hasPersistentKeys)
            {
                errors.Add("DataProtection:KeysPath or DataProtection:BlobUri is required so encryption keys survive restarts.");
            }
        }
        else
        {
            // Non-production: Development auth allowed only when explicitly set.
            if (string.IsNullOrWhiteSpace(authMode))
            {
                errors.Add("Authentication:Mode must be set explicitly to Development or EntraId.");
            }
            else if (!AuthenticationModes.IsDevelopment(authMode) && !AuthenticationModes.IsEntra(authMode))
            {
                errors.Add($"Authentication:Mode '{authMode}' is not supported.");
            }

            if (AuthenticationModes.IsEntra(authMode))
            {
                if (IsPlaceholder(configuration["AzureAd:TenantId"]) || IsPlaceholder(configuration["AzureAd:ClientId"]))
                {
                    errors.Add("EntraId mode requires AzureAd:TenantId and AzureAd:ClientId.");
                }

                if (!HasEntraClientCredential(configuration))
                {
                    errors.Add("EntraId mode requires AzureAd ClientSecret or ClientCertificates for token redemption.");
                }
            }

            if (string.IsNullOrWhiteSpace(db.Provider))
            {
                errors.Add("Database:Provider must be set (Sqlite or SqlServer).");
            }
        }

        return errors;
    }

    public static bool HasEntraClientCredential(IConfiguration configuration)
    {
        if (!IsPlaceholder(configuration["AzureAd:ClientSecret"]))
        {
            return true;
        }

        var certs = configuration.GetSection("AzureAd:ClientCertificates").GetChildren().ToList();
        if (certs.Count == 0)
        {
            return false;
        }

        // Any certificate entry with a source/thumbprint/path counts as configured.
        return certs.Any(c =>
            !string.IsNullOrWhiteSpace(c["SourceType"]) ||
            !string.IsNullOrWhiteSpace(c["CertificateThumbprint"]) ||
            !string.IsNullOrWhiteSpace(c["CertificateDiskPath"]) ||
            !string.IsNullOrWhiteSpace(c["KeyVaultUrl"]));
    }

    public static ProductionReadinessReport BuildReadinessReport(IHostEnvironment env, IConfiguration configuration)
    {
        var authMode = AuthenticationModes.Normalize(configuration["Authentication:Mode"]);
        var db = configuration.GetSection(DatabaseOptions.SectionName).Get<DatabaseOptions>() ?? new DatabaseOptions();
        var dp = configuration.GetSection(DataProtectionOptions.SectionName).Get<DataProtectionOptions>() ?? new DataProtectionOptions();
        var errors = Validate(env, configuration);

        var authReady = env.IsProduction()
            ? AuthenticationModes.IsEntra(authMode) &&
              !IsPlaceholder(configuration["AzureAd:TenantId"]) &&
              !IsPlaceholder(configuration["AzureAd:ClientId"]) &&
              HasEntraClientCredential(configuration)
            : AuthenticationModes.IsDevelopment(authMode) ||
              (AuthenticationModes.IsEntra(authMode) && HasEntraClientCredential(configuration));

        var entraReady = AuthenticationModes.IsEntra(authMode) &&
                         !IsPlaceholder(configuration["AzureAd:TenantId"]) &&
                         !IsPlaceholder(configuration["AzureAd:ClientId"]) &&
                         HasEntraClientCredential(configuration);

        var dbLabel = string.Equals(db.Provider, "SqlServer", StringComparison.OrdinalIgnoreCase)
            ? "Azure SQL / SQL Server"
            : "SQLite";

        var hasBlob = !string.IsNullOrWhiteSpace(dp.BlobUri);
        var hasKeysPath = !string.IsNullOrWhiteSpace(dp.KeysPath);
        var dpPersistent = hasBlob || hasKeysPath;

        // KeysPath alone is single-instance unless the path is a shared persistent mount.
        var dpStatus = hasBlob
            ? ReadinessStatus.Ready
            : hasKeysPath
                ? (env.IsProduction() ? ReadinessStatus.Warning : ReadinessStatus.Ready)
                : (env.IsDevelopment() ? ReadinessStatus.Warning : ReadinessStatus.Blocked);

        var dpLabel = hasBlob
            ? (!string.IsNullOrWhiteSpace(dp.KeyVaultKeyId)
                ? "Persistent shared (Azure Blob + Key Vault)"
                : "Persistent shared (Azure Blob)")
            : hasKeysPath
                ? "Persistent file system (single-instance unless shared mount)"
                : (env.IsDevelopment() ? "Local default App_Data/dp-keys (Development)" : "Not configured");

        var items = new List<ReadinessItem>
        {
            Item("Authentication", authReady ? ReadinessStatus.Ready : ReadinessStatus.Blocked, $"{authMode}"),
            Item("Entra ID", entraReady ? ReadinessStatus.Ready : ReadinessStatus.Blocked,
                entraReady ? "Tenant/Client/credential configured" : "Missing TenantId, ClientId, or client credential"),
            Item("Database",
                env.IsProduction()
                    ? (string.Equals(db.Provider, "SqlServer", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(db.ConnectionString)
                        ? ReadinessStatus.Ready : ReadinessStatus.Blocked)
                    : (!string.IsNullOrWhiteSpace(db.Provider) ? ReadinessStatus.Ready : ReadinessStatus.Blocked),
                dbLabel),
            Item("Data Protection", dpStatus, dpLabel),
            Item("Azure Credentials", ReadinessStatus.Ready, "DefaultAzureCredential / Managed Identity preferred"),
            Item("RBAC", ReadinessStatus.Ready, "Enabled"),
            Item("Audit Logging", ReadinessStatus.Ready, "Enabled (app-level append-only)"),
            Item("Environment Configuration", errors.Count == 0 ? ReadinessStatus.Ready : ReadinessStatus.Blocked, env.EnvironmentName),
            Item("Apply migrations on startup",
                !db.ApplyMigrationsOnStartup || !env.IsProduction() ? ReadinessStatus.Ready : ReadinessStatus.Blocked,
                db.ApplyMigrationsOnStartup ? "Enabled" : "Disabled (deployment-managed)")
        };

        var overall = items.Any(i => i.Status == ReadinessStatus.Blocked)
            ? ReadinessStatus.Blocked
            : items.Any(i => i.Status == ReadinessStatus.Warning)
                ? ReadinessStatus.Warning
                : ReadinessStatus.Ready;

        return new ProductionReadinessReport
        {
            EnvironmentName = env.EnvironmentName,
            AuthenticationMode = authMode,
            AuthenticationReady = authReady,
            EntraReady = entraReady,
            DatabaseProvider = dbLabel,
            DatabaseReady = items.First(i => i.Name == "Database").Status != ReadinessStatus.Blocked,
            DataProtectionPersistent = dpPersistent || env.IsDevelopment(),
            DataProtectionLabel = dpLabel,
            DataProtectionStatus = dpStatus,
            ApplyMigrationsOnStartup = db.ApplyMigrationsOnStartup,
            RbacEnabled = true,
            AuditEnabled = true,
            Issues = errors,
            Items = items,
            OverallStatus = overall
        };
    }

    private static ReadinessItem Item(string name, ReadinessStatus status, string detail) =>
        new() { Name = name, Status = status, Detail = detail };

    private static bool IsPlaceholder(string? value) =>
        string.IsNullOrWhiteSpace(value) ||
        value.Contains("YOUR_", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("REPLACE_", StringComparison.OrdinalIgnoreCase);
}

public enum ReadinessStatus
{
    Ready,
    Warning,
    Blocked
}

public sealed class ReadinessItem
{
    public required string Name { get; init; }
    public ReadinessStatus Status { get; init; }
    public required string Detail { get; init; }
}

public sealed class ProductionReadinessReport
{
    public required string EnvironmentName { get; init; }
    public required string AuthenticationMode { get; init; }
    public bool AuthenticationReady { get; init; }
    public bool EntraReady { get; init; }
    public required string DatabaseProvider { get; init; }
    public bool DatabaseReady { get; init; }
    public bool DataProtectionPersistent { get; init; }
    public required string DataProtectionLabel { get; init; }
    public ReadinessStatus DataProtectionStatus { get; init; } = ReadinessStatus.Blocked;
    public bool ApplyMigrationsOnStartup { get; init; }
    public bool RbacEnabled { get; init; }
    public bool AuditEnabled { get; init; }
    public IReadOnlyList<string> Issues { get; init; } = [];
    public IReadOnlyList<ReadinessItem> Items { get; init; } = [];
    public ReadinessStatus OverallStatus { get; init; } = ReadinessStatus.Blocked;
    public bool IsReady => OverallStatus == ReadinessStatus.Ready;
}
