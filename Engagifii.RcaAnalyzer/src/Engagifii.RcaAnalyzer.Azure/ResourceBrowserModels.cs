using Engagifii.RcaAnalyzer.Domain;

namespace Engagifii.RcaAnalyzer.Azure;

public interface IAzureResourceBrowser
{
    Task<ResourceCatalog> ListAsync(
        string? subscriptionId = null,
        string? resourceGroup = null,
        CancellationToken cancellationToken = default);
}

public sealed class ResourceCatalog
{
    public IReadOnlyList<ResourcePickItem> Plans { get; init; } = [];
    public IReadOnlyList<ResourcePickItem> WebApps { get; init; } = [];
    public IReadOnlyList<ResourcePickItem> AppInsights { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed class ResourcePickItem
{
    public required string Name { get; init; }
    public required TargetKind Kind { get; init; }
    public required string SubscriptionId { get; init; }
    public required string ResourceGroup { get; init; }
    public string? ResourceId { get; init; }
    public string? Label { get; init; }
    /// <summary>Hosting App Service Plan name (web apps only).</summary>
    public string? PlanName { get; init; }
    /// <summary>Hosting App Service Plan ARM id (web apps only).</summary>
    public string? PlanResourceId { get; init; }
    public string Display => string.IsNullOrWhiteSpace(Label) ? Name : $"{Name} ({Label})";
}
