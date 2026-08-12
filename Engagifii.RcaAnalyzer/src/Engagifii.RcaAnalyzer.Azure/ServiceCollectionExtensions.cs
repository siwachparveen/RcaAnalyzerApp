using Engagifii.RcaAnalyzer.Application;
using Engagifii.RcaAnalyzer.Application.Abstractions;
using Engagifii.RcaAnalyzer.Application.Configuration;
using Engagifii.RcaAnalyzer.Application.Playbooks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Engagifii.RcaAnalyzer.Azure;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Shared DI used by CLI and Web — DefaultAzureCredential clients + playbooks + orchestrator.
    /// </summary>
    public static IServiceCollection AddRcaAnalyzer(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RcaAnalyzerOptions>(configuration.GetSection(RcaAnalyzerOptions.SectionName));
        return services.AddRcaAzure();
    }

    public static IServiceCollection AddRcaAzure(this IServiceCollection services)
    {
        services.AddSingleton<AzureCredentialProvider>();
        services.AddSingleton<ScopeValidator>();
        services.AddSingleton<AllowListGuard>();
        services.AddSingleton<IResourceResolver, AzureResourceResolver>();
        services.AddSingleton<IMetricsClient, AzureMetricsClient>();
        services.AddSingleton<IAppInsightsClient, AzureAppInsightsClient>();
        services.AddSingleton<IAzureResourceBrowser, AzureResourceBrowser>();
        services.AddSingleton<IPlaybook, CrmUpdateOrderSequencePlaybook>();
        services.AddSingleton<IPlaybook, AuthGetAllRolesPlaybook>();
        services.AddSingleton<IPlaybook, GenericHeavyApiPlaybook>();
        services.AddSingleton<AnalysisOrchestrator>();
        return services;
    }
}
