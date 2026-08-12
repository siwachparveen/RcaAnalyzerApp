namespace Engagifii.RcaAnalyzer.Application.Configuration;

public sealed class RcaAnalyzerOptions
{
    public const string SectionName = "RcaAnalyzer";

    public List<AllowedScope> AllowedScopes { get; set; } = [];
    public List<KnownAppInsightsMapping> KnownAppInsights { get; set; } = [];
    public string DefaultSubscriptionId { get; set; } = string.Empty;
    public string DefaultResourceGroup { get; set; } = string.Empty;
}

public sealed class AllowedScope
{
    public string SubscriptionId { get; set; } = string.Empty;
    public string ResourceGroup { get; set; } = string.Empty;
    public string? Label { get; set; }
}

public sealed class KnownAppInsightsMapping
{
    public string LogicalName { get; set; } = string.Empty;
    public string? AppId { get; set; }
    public string? ResourceName { get; set; }
    public string? ResourceId { get; set; }
    public string? WebAppName { get; set; }
    public string? PlanName { get; set; }
    public string? Notes { get; set; }
}
