namespace Engagifii.RcaAnalyzer.Domain;

public sealed class AnalysisRequest
{
    public required string SubscriptionId { get; init; }
    public string? ResourceGroup { get; init; }
    public required TargetKind TargetKind { get; init; }
    public required string TargetResourceIdOrName { get; init; }
    public required DateTimeOffset StartUtc { get; init; }
    public required DateTimeOffset EndUtc { get; init; }
    public required DisplayTimeZone DisplayTimeZone { get; init; }
    public string? RoleInstance { get; init; }
    public string? UrlContains { get; init; }
    public string? NameContains { get; init; }
    public double? MinDurationMs { get; init; }

    /// <summary>
    /// When the target is an App Service Plan hosting multiple apps, pin request telemetry
    /// to this web app (and its App Insights mapping when no explicit AI is provided).
    /// </summary>
    public string? PreferredWebAppName { get; init; }

    /// <summary>Optional App Insights resource name override for request/dependency/exception queries.</summary>
    public string? PreferredAppInsightsName { get; init; }

    /// <summary>Optional App Insights ARM resource id override (preferred over name when set).</summary>
    public string? PreferredAppInsightsResourceId { get; init; }
}
