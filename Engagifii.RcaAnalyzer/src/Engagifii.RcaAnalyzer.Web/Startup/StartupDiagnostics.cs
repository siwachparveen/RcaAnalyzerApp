using System.Reflection;
using Engagifii.RcaAnalyzer.Persistence;
using Engagifii.RcaAnalyzer.Web.Configuration;
using Engagifii.RcaAnalyzer.Web.Startup;

namespace Engagifii.RcaAnalyzer.Web.Startup;

public static class StartupDiagnostics
{
    public static void LogSafeStartupConfiguration(ILogger logger, IHostEnvironment env, IConfiguration configuration)
    {
        var authMode = AuthenticationModes.Normalize(configuration["Authentication:Mode"]);
        var dbProvider = configuration["Database:Provider"] ?? "unknown";
        var applyMigrations = configuration.GetValue("Database:ApplyMigrationsOnStartup", true);
        var hasConnection = !string.IsNullOrWhiteSpace(configuration["Database:ConnectionString"]);
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown";
        var informational = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? version;

        logger.LogInformation(
            "Startup configuration resolved Environment={Environment} Authentication={Authentication} Database={Database} ConnectionConfigured={ConnectionConfigured} ApplyMigrationsOnStartup={ApplyMigrations} AzureCredential={AzureCredential} DataProtection={DataProtection} Version={Version}",
            env.EnvironmentName,
            authMode,
            dbProvider,
            hasConnection,
            applyMigrations,
            "DefaultAzureCredential/ManagedIdentity preferred",
            DataProtectionExtensions.DescribeDataProtection(configuration, env),
            informational);
    }
}
