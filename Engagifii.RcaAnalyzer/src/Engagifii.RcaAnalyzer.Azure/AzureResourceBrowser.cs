using Azure.ResourceManager.AppService;
using Azure.ResourceManager.ApplicationInsights;
using Engagifii.RcaAnalyzer.Application.Configuration;
using Engagifii.RcaAnalyzer.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Engagifii.RcaAnalyzer.Azure;

public sealed class AzureResourceBrowser : IAzureResourceBrowser
{
    private readonly AzureCredentialProvider _credentials;
    private readonly RcaAnalyzerOptions _options;
    private readonly ScopeValidator _scopeValidator;
    private readonly ILogger<AzureResourceBrowser>? _logger;

    public AzureResourceBrowser(
        AzureCredentialProvider credentials,
        IOptions<RcaAnalyzerOptions> options,
        ScopeValidator scopeValidator,
        ILogger<AzureResourceBrowser>? logger = null)
    {
        _credentials = credentials;
        _options = options.Value;
        _scopeValidator = scopeValidator;
        _logger = logger;
    }

    public async Task<ResourceCatalog> ListAsync(
        string? subscriptionId = null,
        string? resourceGroup = null,
        CancellationToken cancellationToken = default)
    {
        var warnings = new List<string>();
        var plans = new List<ResourcePickItem>();
        var apps = new List<ResourcePickItem>();
        var ais = new List<ResourcePickItem>();

        var scopes = ResolveScopes(subscriptionId, resourceGroup);
        var arm = _credentials.CreateArmClient();

        foreach (var scope in scopes)
        {
            _scopeValidator.EnsureAllowed(scope.SubscriptionId, scope.ResourceGroup);

            if (string.IsNullOrWhiteSpace(scope.ResourceGroup))
            {
                await BrowseSubscriptionAsync(arm, scope, plans, apps, ais, warnings, cancellationToken);
            }
            else
            {
                await BrowseResourceGroupAsync(arm, scope, plans, apps, ais, warnings, cancellationToken);
            }
        }

        foreach (var known in _options.KnownAppInsights.Where(k => !string.IsNullOrWhiteSpace(k.ResourceName) || !string.IsNullOrWhiteSpace(k.AppId)))
        {
            var rg = TryResourceGroupFromId(known.ResourceId) ?? _options.DefaultResourceGroup;
            var sub = TrySubscriptionFromId(known.ResourceId) ?? _options.DefaultSubscriptionId;
            if (string.IsNullOrWhiteSpace(sub) || string.IsNullOrWhiteSpace(rg))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(subscriptionId) &&
                !string.Equals(sub, subscriptionId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(resourceGroup) &&
                !string.Equals(rg, resourceGroup, StringComparison.OrdinalIgnoreCase))
            {
                // Still include known AI mapped to other RGs when browsing default prod — Auth AI lives in ShadowStep.
                // Only filter when user explicitly picked a different RG that isn't this AI's RG.
            }

            ais.Add(new ResourcePickItem
            {
                Name = known.ResourceName ?? known.LogicalName,
                Kind = TargetKind.AppInsights,
                SubscriptionId = sub,
                ResourceGroup = rg,
                ResourceId = known.ResourceId,
                Label = known.LogicalName
            });
        }

        var knownLabelByName = _options.KnownAppInsights
            .Where(k => !string.IsNullOrWhiteSpace(k.ResourceName) && !string.IsNullOrWhiteSpace(k.LogicalName))
            .GroupBy(k => k.ResourceName!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().LogicalName, StringComparer.OrdinalIgnoreCase);

        return new ResourceCatalog
        {
            Plans = plans.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            WebApps = apps.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            AppInsights = ais
                .GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                // Prefer the live-discovered component (carries correct RG/subscription for resolution),
                // falling back to a known mapping only when no live component was found.
                .Select(g => PreferLive(g, knownLabelByName))
                .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            Warnings = warnings
        };
    }

    private async Task BrowseResourceGroupAsync(
        global::Azure.ResourceManager.ArmClient arm,
        AllowedScope scope,
        List<ResourcePickItem> plans,
        List<ResourcePickItem> apps,
        List<ResourcePickItem> ais,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        try
        {
            var rg = arm.GetResourceGroupResource(
                new global::Azure.Core.ResourceIdentifier(
                    AzureResourceId.ResourceGroup(scope.SubscriptionId, scope.ResourceGroup)));

            await foreach (var plan in rg.GetAppServicePlans().GetAllAsync(cancellationToken: cancellationToken))
            {
                plans.Add(ToItem(plan.Data.Name, TargetKind.AppServicePlan, scope.SubscriptionId, scope.ResourceGroup, plan.Id.ToString(), scope.Label));
            }

            await foreach (var site in rg.GetWebSites().GetAllAsync(cancellationToken: cancellationToken))
            {
                var planId = site.Data.AppServicePlanId?.ToString();
                apps.Add(ToItem(
                    site.Data.Name,
                    TargetKind.WebApp,
                    scope.SubscriptionId,
                    scope.ResourceGroup,
                    site.Id.ToString(),
                    scope.Label,
                    planName: PlanNameFromId(planId),
                    planResourceId: planId));
            }

            await foreach (var component in rg.GetApplicationInsightsComponents().GetAllAsync(cancellationToken: cancellationToken))
            {
                ais.Add(ToItem(component.Data.Name, TargetKind.AppInsights, scope.SubscriptionId, scope.ResourceGroup, component.Id.ToString(), scope.Label));
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Could not list resources in {scope.ResourceGroup}: {ex.Message}");
            _logger?.LogWarning(ex, "Resource browse failed for {Rg}", scope.ResourceGroup);
        }
    }

    private async Task BrowseSubscriptionAsync(
        global::Azure.ResourceManager.ArmClient arm,
        AllowedScope scope,
        List<ResourcePickItem> plans,
        List<ResourcePickItem> apps,
        List<ResourcePickItem> ais,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        var subscription = arm.GetSubscriptionResource(
            new global::Azure.Core.ResourceIdentifier($"/subscriptions/{scope.SubscriptionId}"));

        try
        {
            await foreach (var component in subscription.GetApplicationInsightsComponentsAsync(cancellationToken))
            {
                var rg = TryResourceGroupFromId(component.Id.ToString()) ?? "";
                ais.Add(ToItem(component.Data.Name, TargetKind.AppInsights, scope.SubscriptionId, rg, component.Id.ToString(), scope.Label));
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Could not list App Insights in subscription: {ex.Message}");
            _logger?.LogWarning(ex, "Subscription-wide App Insights browse failed");
        }

        try
        {
            await foreach (var plan in subscription.GetAppServicePlansAsync(cancellationToken: cancellationToken))
            {
                var rg = TryResourceGroupFromId(plan.Id.ToString()) ?? "";
                plans.Add(ToItem(plan.Data.Name, TargetKind.AppServicePlan, scope.SubscriptionId, rg, plan.Id.ToString(), scope.Label));
            }

            await foreach (var site in subscription.GetWebSitesAsync(cancellationToken: cancellationToken))
            {
                var rg = TryResourceGroupFromId(site.Id.ToString()) ?? "";
                var planId = site.Data.AppServicePlanId?.ToString();
                apps.Add(ToItem(
                    site.Data.Name,
                    TargetKind.WebApp,
                    scope.SubscriptionId,
                    rg,
                    site.Id.ToString(),
                    scope.Label,
                    planName: PlanNameFromId(planId),
                    planResourceId: planId));
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Could not list App Service resources in subscription: {ex.Message}");
            _logger?.LogWarning(ex, "Subscription-wide App Service browse failed");
        }
    }

    private static ResourcePickItem ToItem(
        string name,
        TargetKind kind,
        string subscriptionId,
        string resourceGroup,
        string resourceId,
        string? label,
        string? planName = null,
        string? planResourceId = null) =>
        new()
        {
            Name = name,
            Kind = kind,
            SubscriptionId = subscriptionId,
            ResourceGroup = resourceGroup,
            ResourceId = resourceId,
            Label = label,
            PlanName = planName,
            PlanResourceId = planResourceId
        };

    private static string? PlanNameFromId(string? planResourceId)
    {
        if (string.IsNullOrWhiteSpace(planResourceId)) return null;
        var parts = planResourceId.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? null : parts[^1];
    }

    private static ResourcePickItem PreferLive(
        IEnumerable<ResourcePickItem> group,
        IReadOnlyDictionary<string, string> knownLabelByName)
    {
        var items = group.ToList();
        // A live component has a full ARM ResourceId under /providers/microsoft.insights/components.
        var chosen = items.FirstOrDefault(i =>
                         i.ResourceId?.Contains("/microsoft.insights/components/", StringComparison.OrdinalIgnoreCase) == true)
                     ?? items[0];

        // Adopt the friendly logical label (e.g. CRM/Auth/Identity) when a known mapping matches by name.
        if (knownLabelByName.TryGetValue(chosen.Name, out var logicalLabel))
        {
            return new ResourcePickItem
            {
                Name = chosen.Name,
                Kind = chosen.Kind,
                SubscriptionId = chosen.SubscriptionId,
                ResourceGroup = chosen.ResourceGroup,
                ResourceId = chosen.ResourceId,
                Label = logicalLabel,
                PlanName = chosen.PlanName,
                PlanResourceId = chosen.PlanResourceId
            };
        }

        return chosen;
    }

    private IReadOnlyList<AllowedScope> ResolveScopes(string? subscriptionId, string? resourceGroup)
    {
        if (!string.IsNullOrWhiteSpace(subscriptionId) && !string.IsNullOrWhiteSpace(resourceGroup))
        {
            return
            [
                new AllowedScope
                {
                    SubscriptionId = subscriptionId,
                    ResourceGroup = resourceGroup,
                    Label = "selected"
                }
            ];
        }

        if (_options.AllowedScopes.Count > 0)
        {
            return _options.AllowedScopes;
        }

        var sub = subscriptionId ?? _options.DefaultSubscriptionId;
        var rg = resourceGroup ?? _options.DefaultResourceGroup;
        if (string.IsNullOrWhiteSpace(sub) || string.IsNullOrWhiteSpace(rg))
        {
            throw new InvalidOperationException("Configure AllowedScopes or DefaultSubscriptionId/DefaultResourceGroup.");
        }

        return [new AllowedScope { SubscriptionId = sub, ResourceGroup = rg, Label = "default" }];
    }

    private static string? TryResourceGroupFromId(string? resourceId)
    {
        if (string.IsNullOrWhiteSpace(resourceId)) return null;
        var parts = resourceId.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var idx = Array.FindIndex(parts, p => p.Equals("resourceGroups", StringComparison.OrdinalIgnoreCase));
        return idx >= 0 && idx + 1 < parts.Length ? parts[idx + 1] : null;
    }

    private static string? TrySubscriptionFromId(string? resourceId)
    {
        if (string.IsNullOrWhiteSpace(resourceId)) return null;
        var parts = resourceId.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var idx = Array.FindIndex(parts, p => p.Equals("subscriptions", StringComparison.OrdinalIgnoreCase));
        return idx >= 0 && idx + 1 < parts.Length ? parts[idx + 1] : null;
    }
}
