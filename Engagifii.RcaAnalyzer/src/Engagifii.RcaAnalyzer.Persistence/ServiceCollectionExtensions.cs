using Engagifii.RcaAnalyzer.Persistence.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Engagifii.RcaAnalyzer.Persistence;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddRcaPersistence(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<RcaDbContext>(options =>
            options.UseSqlite(connectionString));

        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<IUserDirectory, UserDirectory>();
        services.AddScoped<IAnalysisHistoryService, AnalysisHistoryService>();
        services.AddScoped<ISavedReportService, SavedReportService>();
        services.AddScoped<IAzureConnectionStore, AzureConnectionStore>();
        return services;
    }

    public static async Task InitializeRcaDatabaseAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<RcaDbContext>();
        await db.Database.MigrateAsync();
    }
}
