using Engagifii.RcaAnalyzer.Domain.Screenshot;

namespace Engagifii.RcaAnalyzer.Application.Screenshot;

public interface IScreenshotAnalysisProvider
{
    string Name { get; }
    bool IsConfigured { get; }
    Task<ScreenshotAnalysisContext> ExtractAsync(
        Stream imageStream,
        string contentType,
        CancellationToken cancellationToken = default);
}

/// <summary>Thin wrapper that never invents fields — delegates to the configured provider.</summary>
public interface IScreenshotContextExtractor
{
    bool IsConfigured { get; }
    string ProviderName { get; }
    Task<ScreenshotAnalysisContext> ExtractAsync(
        Stream imageStream,
        string contentType,
        CancellationToken cancellationToken = default);
}

public sealed class ScreenshotContextExtractor : IScreenshotContextExtractor
{
    private readonly IScreenshotAnalysisProvider _provider;

    public ScreenshotContextExtractor(IScreenshotAnalysisProvider provider) => _provider = provider;

    public bool IsConfigured => _provider.IsConfigured;
    public string ProviderName => _provider.Name;

    public async Task<ScreenshotAnalysisContext> ExtractAsync(
        Stream imageStream,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        if (!_provider.IsConfigured)
        {
            return new ScreenshotAnalysisContext
            {
                ProviderName = _provider.Name,
                Warnings = ["Screenshot analysis provider is not configured."]
            };
        }

        var ctx = await _provider.ExtractAsync(imageStream, contentType, cancellationToken);
        ctx.ProviderName ??= _provider.Name;
        return ctx;
    }
}
