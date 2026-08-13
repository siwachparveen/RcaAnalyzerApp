using Engagifii.RcaAnalyzer.Persistence.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Engagifii.RcaAnalyzer.Persistence;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddRcaPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        var provider = configuration["Database:Provider"] ?? "Sqlite";
        var connectionString = configuration["Database:ConnectionString"];
        var applyMigrations = configuration.GetValue("Database:ApplyMigrationsOnStartup", true);

        services.AddSingleton(new PersistenceRuntimeOptions(provider, applyMigrations));
        services.AddSingleton<AppendOnlyAuditInterceptor>();

        services.AddDbContext<RcaDbContext>((sp, options) =>
        {
            options.AddInterceptors(sp.GetRequiredService<AppendOnlyAuditInterceptor>());
            if (string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(connectionString))
                {
                    throw new InvalidOperationException("Database:ConnectionString is required when Provider=SqlServer.");
                }

                options.UseSqlServer(connectionString);
            }
            else if (string.Equals(provider, "Sqlite", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(connectionString))
                {
                    throw new InvalidOperationException("Database:ConnectionString is required when Provider=Sqlite.");
                }

                options.UseSqlite(connectionString);
            }
            else
            {
                throw new InvalidOperationException($"Unsupported Database:Provider '{provider}'. Use Sqlite or SqlServer.");
            }
        });

        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<IUserDirectory, UserDirectory>();
        services.AddScoped<IAnalysisHistoryService, AnalysisHistoryService>();
        services.AddScoped<ISavedReportService, SavedReportService>();
        services.AddScoped<IAzureConnectionStore, AzureConnectionStore>();
        services.AddScoped<IEnvironmentAccessService, EnvironmentAccessService>();
        services.AddScoped<IScreenshotAnalysisStore, ScreenshotAnalysisStore>();
        return services;
    }

    /// <summary>Backward-compatible helper for tests.</summary>
    public static IServiceCollection AddRcaPersistence(this IServiceCollection services, string sqliteConnectionString)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = "Sqlite",
                ["Database:ConnectionString"] = sqliteConnectionString,
                ["Database:ApplyMigrationsOnStartup"] = "true"
            })
            .Build();
        return services.AddRcaPersistence(config);
    }

    public static async Task InitializeRcaDatabaseAsync(this IServiceProvider services, bool isProduction)
    {
        await using var scope = services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var options = sp.GetRequiredService<PersistenceRuntimeOptions>();
        var db = sp.GetRequiredService<RcaDbContext>();
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("RcaPersistence");

        var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();

        if (options.ApplyMigrationsOnStartup && !isProduction)
        {
            if (pending.Count > 0)
            {
                logger.LogInformation("Applying {Count} EF migrations on startup (non-Production).", pending.Count);
            }

            await db.Database.MigrateAsync();
            return;
        }

        if (pending.Count > 0)
        {
            logger.LogError(
                "Pending EF migrations detected ({Count}): {Migrations}. Apply them in deployment before starting Production.",
                pending.Count,
                string.Join(", ", pending));
            if (isProduction)
            {
                throw new InvalidOperationException(
                    "Pending database migrations detected in Production. Apply migrations during deployment before starting the app.");
            }
        }
        else
        {
            logger.LogInformation(
                "Database schema is up to date (ApplyMigrationsOnStartup={Apply}).",
                options.ApplyMigrationsOnStartup);
        }
    }
}

public sealed record PersistenceRuntimeOptions(string Provider, bool ApplyMigrationsOnStartup);
