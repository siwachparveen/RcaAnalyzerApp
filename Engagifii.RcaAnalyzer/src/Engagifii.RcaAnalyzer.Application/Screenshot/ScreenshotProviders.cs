using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Azure.Core;
using Engagifii.RcaAnalyzer.Domain.Screenshot;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Engagifii.RcaAnalyzer.Application.Screenshot;

public sealed class ScreenshotAnalysisOptions
{
    public const string SectionName = "ScreenshotAnalysis";

    public bool Enabled { get; set; }
    /// <summary>None | AzureOpenAI | Disabled</summary>
    public string Provider { get; set; } = "None";
    public int MaxFileSizeBytes { get; set; } = 5 * 1024 * 1024;
    public int PeakPlusMinusMinutes { get; set; } = 2;
    public double MetricMatchTolerancePercent { get; set; } = 5;
    public string StorageProvider { get; set; } = "Local"; // Local | AzureBlob
    public string? LocalStoragePath { get; set; }
    public string? BlobContainerUri { get; set; }
    public AzureOpenAiScreenshotOptions AzureOpenAI { get; set; } = new();
}

public sealed class AzureOpenAiScreenshotOptions
{
    public string? Endpoint { get; set; }
    public string? ApiKey { get; set; }
    public string? DeploymentName { get; set; }
    public string ApiVersion { get; set; } = "2024-08-01-preview";

    /// <summary>ApiKey | AzureAd. AzureAd uses DefaultAzureCredential (Managed Identity / Entra) and needs no secret.</summary>
    public string AuthMode { get; set; } = "ApiKey";

    /// <summary>Token scope for AzureAd auth. Defaults to Azure Cognitive Services.</summary>
    public string Scope { get; set; } = "https://cognitiveservices.azure.com/.default";
}

public static class ScreenshotAuthModes
{
    public const string ApiKey = "ApiKey";
    public const string AzureAd = "AzureAd";

    public static bool IsAzureAd(string? mode) =>
        string.Equals(mode, AzureAd, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mode, "Entra", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mode, "DefaultAzureCredential", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Development/test provider that does not invent Azure context.
/// Returns empty extraction so the user (or tests) supply fields explicitly.
/// </summary>
public sealed class FakeScreenshotAnalysisProvider : IScreenshotAnalysisProvider
{
    public string Name => "Fake";
    public bool IsConfigured => true;

    public Task<ScreenshotAnalysisContext> ExtractAsync(
        Stream imageStream,
        string contentType,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ScreenshotAnalysisContext
        {
            ProviderName = Name,
            Warnings =
            [
                "Fake/development provider does not invent screenshot fields. Enter or confirm context manually."
            ]
        });
}

/// <summary>Provider when screenshot analysis is disabled or not configured.</summary>
public sealed class DisabledScreenshotAnalysisProvider : IScreenshotAnalysisProvider
{
    public string Name => "Disabled";
    public bool IsConfigured => false;

    public Task<ScreenshotAnalysisContext> ExtractAsync(
        Stream imageStream,
        string contentType,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ScreenshotAnalysisContext
        {
            ProviderName = Name,
            Warnings =
            [
                "Screenshot analysis is not configured. Configure ScreenshotAnalysis:Provider or use Manual Analysis."
            ]
        });
}

/// <summary>
/// Azure OpenAI vision chat completion. Requires Endpoint, ApiKey, DeploymentName.
/// Does not invent fields — prompts the model to return null for undetected values.
/// </summary>
public sealed class AzureOpenAiScreenshotAnalysisProvider : IScreenshotAnalysisProvider
{
    private readonly ScreenshotAnalysisOptions _options;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<AzureOpenAiScreenshotAnalysisProvider> _logger;
    private readonly TokenCredential? _credential;

    public AzureOpenAiScreenshotAnalysisProvider(
        IOptions<ScreenshotAnalysisOptions> options,
        IHttpClientFactory httpClientFactory,
        ILogger<AzureOpenAiScreenshotAnalysisProvider> logger,
        TokenCredential? credential = null)
    {
        _options = options.Value;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _credential = credential;
    }

    public string Name => "AzureOpenAI";

    private bool UsesAzureAd => ScreenshotAuthModes.IsAzureAd(_options.AzureOpenAI.AuthMode);

    public bool IsConfigured =>
        _options.Enabled &&
        string.Equals(_options.Provider, "AzureOpenAI", StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(_options.AzureOpenAI.Endpoint) &&
        !string.IsNullOrWhiteSpace(_options.AzureOpenAI.DeploymentName) &&
        (UsesAzureAd ? _credential is not null : HasUsableApiKey);

    private bool HasUsableApiKey =>
        !string.IsNullOrWhiteSpace(_options.AzureOpenAI.ApiKey) &&
        !_options.AzureOpenAI.ApiKey.Contains("YOUR_", StringComparison.OrdinalIgnoreCase) &&
        !_options.AzureOpenAI.ApiKey.Contains("REPLACE_", StringComparison.OrdinalIgnoreCase);

    public async Task<ScreenshotAnalysisContext> ExtractAsync(
        Stream imageStream,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            return await new DisabledScreenshotAnalysisProvider()
                .ExtractAsync(imageStream, contentType, cancellationToken);
        }

        await using var ms = new MemoryStream();
        await imageStream.CopyToAsync(ms, cancellationToken);
        var bytes = ms.ToArray();
        var b64 = Convert.ToBase64String(bytes);
        var mime = string.IsNullOrWhiteSpace(contentType) ? "image/png" : contentType;

        var endpoint = _options.AzureOpenAI.Endpoint!.TrimEnd('/');
        var url =
            $"{endpoint}/openai/deployments/{_options.AzureOpenAI.DeploymentName}/chat/completions?api-version={_options.AzureOpenAI.ApiVersion}";

        var prompt = """
            You analyze Azure Portal metric screenshots for RCA context extraction.
            Return ONLY valid JSON with these keys (use null when not visible — never invent):
            resourceName, resourceType, metricName, metricValue, peakValue, peakTimestamp,
            chartRange, timezone, subscription, resourceGroup, applicationInsightsName,
            chartTitle, aggregation, timeGranularity, metricNamespace, environmentHint,
            filters (array of strings), warnings (array of strings).
            timezone must be UTC, IST, or null if unclear.
            peakTimestamp and chartRange should keep the visible local time text.
            Do not guess missing values.
            """;

        var body = new
        {
            messages = new object[]
            {
                new { role = "system", content = prompt },
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = "Extract Azure spike analysis context from this screenshot." },
                        new
                        {
                            type = "image_url",
                            image_url = new { url = $"data:{mime};base64,{b64}" }
                        }
                    }
                }
            },
            temperature = 0,
            max_tokens = 1200
        };

        var client = _httpClientFactory.CreateClient(nameof(AzureOpenAiScreenshotAnalysisProvider));
        using var request = new HttpRequestMessage(HttpMethod.Post, url);

        if (UsesAzureAd)
        {
            var token = await _credential!.GetTokenAsync(
                new TokenRequestContext(new[] { _options.AzureOpenAI.Scope }),
                cancellationToken);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        }
        else
        {
            request.Headers.Add("api-key", _options.AzureOpenAI.ApiKey);
        }

        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var response = await client.SendAsync(request, cancellationToken);
            sw.Stop();
            _logger.LogInformation(
                "Screenshot vision provider completed Provider={Provider} StatusCode={StatusCode} LatencyMs={LatencyMs} Bytes={Bytes}",
                Name, (int)response.StatusCode, sw.ElapsedMilliseconds, bytes.Length);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Screenshot vision provider failed with status {StatusCode}", (int)response.StatusCode);
                return new ScreenshotAnalysisContext
                {
                    ProviderName = Name,
                    Warnings = ["Unable to analyze screenshot. The image analysis provider returned an error."]
                };
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var content = doc.RootElement
                .GetProperty("choices")[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString();

            var json = ExtractJsonObject(content);
            return ScreenshotExtractionParser.FromProviderJson(json, Name);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            _logger.LogWarning(ex, "Screenshot vision provider failed after {LatencyMs}ms", sw.ElapsedMilliseconds);
            return new ScreenshotAnalysisContext
            {
                ProviderName = Name,
                Warnings = ["Unable to analyze screenshot. The image could not be processed."]
            };
        }
    }

    private static string? ExtractJsonObject(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }

        var start = content.IndexOf('{');
        var end = content.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            return null;
        }

        return content[start..(end + 1)];
    }
}
