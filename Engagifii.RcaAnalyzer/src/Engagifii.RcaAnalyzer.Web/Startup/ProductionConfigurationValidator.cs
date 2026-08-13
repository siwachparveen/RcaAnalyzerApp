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
            }

            if (string.IsNullOrWhiteSpace(db.Provider))
            {
                errors.Add("Database:Provider must be set (Sqlite or SqlServer).");
            }
        }

        return errors;
    }

    public static ProductionReadinessReport BuildReadinessReport(IHostEnvironment env, IConfiguration configuration)
    {
        var authMode = AuthenticationModes.Normalize(configuration["Authentication:Mode"]);
        var db = configuration.GetSection(DatabaseOptions.SectionName).Get<DatabaseOptions>() ?? new DatabaseOptions();
        var dp = configuration.GetSection(DataProtectionOptions.SectionName).Get<DataProtectionOptions>() ?? new DataProtectionOptions();
        var errors = Validate(env, configuration);

        var authReady = env.IsProduction()
            ? AuthenticationModes.IsEntra(authMode) && !IsPlaceholder(configuration["AzureAd:TenantId"]) && !IsPlaceholder(configuration["AzureAd:ClientId"])
            : AuthenticationModes.IsDevelopment(authMode) || AuthenticationModes.IsEntra(authMode);

        var entraReady = AuthenticationModes.IsEntra(authMode) &&
                         !IsPlaceholder(configuration["AzureAd:TenantId"]) &&
                         !IsPlaceholder(configuration["AzureAd:ClientId"]);

        var dbLabel = string.Equals(db.Provider, "SqlServer", StringComparison.OrdinalIgnoreCase)
            ? "Azure SQL / SQL Server"
            : "SQLite";

        var dpPersistent = !string.IsNullOrWhiteSpace(dp.KeysPath) || !string.IsNullOrWhiteSpace(dp.BlobUri);

        return new ProductionReadinessReport
        {
            EnvironmentName = env.EnvironmentName,
            AuthenticationMode = authMode,
            AuthenticationReady = authReady,
            EntraReady = entraReady,
            DatabaseProvider = dbLabel,
            DatabaseReady = env.IsProduction()
                ? string.Equals(db.Provider, "SqlServer", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(db.ConnectionString)
                : !string.IsNullOrWhiteSpace(db.Provider),
            DataProtectionPersistent = dpPersistent || env.IsDevelopment(),
            DataProtectionLabel = dpPersistent
                ? (!string.IsNullOrWhiteSpace(dp.BlobUri) ? "Persistent (Azure Blob)" : "Persistent (file system)")
                : (env.IsDevelopment() ? "Ephemeral / local (Development)" : "Not configured"),
            ApplyMigrationsOnStartup = db.ApplyMigrationsOnStartup,
            RbacEnabled = true,
            AuditEnabled = true,
            Issues = errors
        };
    }

    private static bool IsPlaceholder(string? value) =>
        string.IsNullOrWhiteSpace(value) ||
        value.Contains("YOUR_", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("REPLACE_", StringComparison.OrdinalIgnoreCase);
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
    public bool ApplyMigrationsOnStartup { get; init; }
    public bool RbacEnabled { get; init; }
    public bool AuditEnabled { get; init; }
    public IReadOnlyList<string> Issues { get; init; } = [];
    public bool IsReady => Issues.Count == 0 && AuthenticationReady && DatabaseReady && DataProtectionPersistent;
}
