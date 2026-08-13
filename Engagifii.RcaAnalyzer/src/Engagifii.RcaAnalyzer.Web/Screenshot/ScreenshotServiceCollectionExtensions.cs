using Azure.Core;
using Engagifii.RcaAnalyzer.Application.Screenshot;
using Engagifii.RcaAnalyzer.Azure;
using Engagifii.RcaAnalyzer.Web.Screenshot;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Engagifii.RcaAnalyzer.Web.Screenshot;

public static class ScreenshotServiceCollectionExtensions
{
    public static IServiceCollection AddScreenshotAnalysis(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ScreenshotAnalysisOptions>(configuration.GetSection(ScreenshotAnalysisOptions.SectionName));
        services.AddHttpClient(nameof(AzureOpenAiScreenshotAnalysisProvider));

        // Reuse the shared DefaultAzureCredential so AzureAd auth needs no separate secret.
        services.TryAddSingleton<TokenCredential>(sp =>
            sp.GetRequiredService<AzureCredentialProvider>().Credential);

        services.AddSingleton<IScreenshotAnalysisProvider>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<ScreenshotAnalysisOptions>>().Value;
            var env = sp.GetRequiredService<IHostEnvironment>();
            if (options.Enabled &&
                string.Equals(options.Provider, "AzureOpenAI", StringComparison.OrdinalIgnoreCase))
            {
                return ActivatorUtilities.CreateInstance<AzureOpenAiScreenshotAnalysisProvider>(sp);
            }

            // Fake provider is for Development/tests only — never invents Azure context.
            if (options.Enabled &&
                string.Equals(options.Provider, "Fake", StringComparison.OrdinalIgnoreCase) &&
                !env.IsProduction())
            {
                return new FakeScreenshotAnalysisProvider();
            }

            return new DisabledScreenshotAnalysisProvider();
        });

        services.AddSingleton<IScreenshotContextExtractor, ScreenshotContextExtractor>();

        services.AddSingleton<IScreenshotBlobStore>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<ScreenshotAnalysisOptions>>().Value;
            if (string.Equals(options.StorageProvider, "AzureBlob", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(options.BlobContainerUri))
            {
                return ActivatorUtilities.CreateInstance<AzureBlobScreenshotStore>(sp);
            }

            return ActivatorUtilities.CreateInstance<LocalScreenshotBlobStore>(sp);
        });

        services.AddScoped<ScreenshotResourceMatcher>();
        services.AddScoped<ScreenshotTelemetryValidator>();
        services.AddScoped<ScreenshotAnalysisWorkflowService>();
        return services;
    }
}
