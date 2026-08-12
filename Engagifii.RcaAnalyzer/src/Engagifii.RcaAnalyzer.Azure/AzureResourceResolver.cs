using Azure;
using Azure.Core;
using Azure.ResourceManager;
using Azure.ResourceManager.AppService;
using Azure.ResourceManager.ApplicationInsights;
using Azure.ResourceManager.Resources;
using Engagifii.RcaAnalyzer.Application.Abstractions;
using Engagifii.RcaAnalyzer.Application.Configuration;
using Engagifii.RcaAnalyzer.Domain;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Engagifii.RcaAnalyzer.Azure;

public sealed class AzureResourceResolver : IResourceResolver
{
    private readonly AzureCredentialProvider _credentials;
    private readonly RcaAnalyzerOptions _options;
    private readonly ScopeValidator _scopeValidator;
    private readonly ILogger<AzureResourceResolver>? _logger;

    public AzureResourceResolver(
        AzureCredentialProvider credentials,
        IOptions<RcaAnalyzerOptions> options,
        ScopeValidator scopeValidator,
        ILogger<AzureResourceResolver>? logger = null)
    {
        _credentials = credentials;
        _options = options.Value;
        _scopeValidator = scopeValidator;
        _logger = logger;
    }

    public async Task<ResolvedTarget> ResolveAsync(AnalysisRequest request, CancellationToken cancellationToken = default)
    {
        var subscriptionId = request.SubscriptionId;
        var rg = request.ResourceGroup ?? _options.DefaultResourceGroup;
        if (string.IsNullOrWhiteSpace(rg))
        {
            throw new InvalidOperationException("Resource group is required (--rg or DefaultResourceGroup in config).");
        }

        _scopeValidator.EnsureAllowed(subscriptionId, rg);

        var arm = _credentials.CreateArmClient();
        var rgResource = arm.GetResourceGroupResource(
            new ResourceIdentifier(AzureResourceId.ResourceGroup(subscriptionId, rg)));

        AzureResourceId.TryParseName(request.TargetResourceIdOrName, out var name);
        var warnings = new List<string>();

        return request.TargetKind switch
        {
            TargetKind.AppServicePlan => await ResolveFromPlanAsync(rgResource, subscriptionId, rg, name, request, warnings, cancellationToken),
            TargetKind.WebApp => await ResolveFromWebAppAsync(rgResource, subscriptionId, rg, name, warnings, cancellationToken),
            TargetKind.AppInsights => await ResolveFromAppInsightsAsync(rgResource, subscriptionId, rg, name, warnings, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(request.TargetKind))
        };
    }

    private async Task<ResolvedTarget> ResolveFromPlanAsync(
        ResourceGroupResource rgResource,
        string subscriptionId,
        string rg,
        string planName,
        AnalysisRequest request,
        List<string> warnings,
        CancellationToken ct)
    {
        var plan = await FindPlanAsync(rgResource, planName, ct).ConfigureAwait(false)
                   ?? throw new InvalidOperationException($"App Service Plan `{planName}` not found in {rg}.");

        var sites = new List<WebSiteResource>();
        await foreach (var site in rgResource.GetWebSites().GetAllAsync(cancellationToken: ct).ConfigureAwait(false))
        {
            var serverFarmId = site.Data.AppServicePlanId?.ToString() ?? string.Empty;
            if (serverFarmId.Equals(plan.Id.ToString(), StringComparison.OrdinalIgnoreCase) ||
                serverFarmId.EndsWith($"/{planName}", StringComparison.OrdinalIgnoreCase))
            {
                sites.Add(site);
            }
        }

        // Sites may live in other RGs on the same plan — also match from catalog isn't available here;
        // subscription-wide listing is UI-side. For ARM resolution, also scan is limited to this RG.
        // Prefer explicit web app preference even if not found in this RG list.
        if (sites.Count == 0)
        {
            warnings.Add($"No web apps found hosted on plan `{planName}` in RG `{rg}`.");
        }

        WebSiteResource? primary = null;
        if (!string.IsNullOrWhiteSpace(request.PreferredWebAppName))
        {
            primary = sites.FirstOrDefault(s =>
                s.Data.Name.Equals(request.PreferredWebAppName, StringComparison.OrdinalIgnoreCase));

            if (primary is null)
            {
                primary = await FindWebAppOnPlanAcrossSubscriptionAsync(
                    subscriptionId, plan.Id.ToString(), planName, request.PreferredWebAppName, warnings, ct)
                    .ConfigureAwait(false);
            }

            if (primary is null)
            {
                warnings.Add(
                    $"Preferred web app `{request.PreferredWebAppName}` was not found on plan `{planName}`. " +
                    "App metrics may be incomplete; App Insights override (if set) will still be used.");
            }
            else if (!sites.Any(s => s.Id == primary.Id))
            {
                sites.Add(primary);
            }
        }

        primary ??= sites.FirstOrDefault();

        (string? ResourceId, string? Name, string? AppId)? ai = null;
        if (!string.IsNullOrWhiteSpace(request.PreferredAppInsightsResourceId) ||
            !string.IsNullOrWhiteSpace(request.PreferredAppInsightsName))
        {
            ai = await ResolvePreferredAppInsightsAsync(request, warnings, ct).ConfigureAwait(false);
        }

        if (ai is null && primary is not null)
        {
            ai = await ResolveAppInsightsForSiteAsync(primary, warnings, ct).ConfigureAwait(false);
        }

        if (ai is null && !string.IsNullOrWhiteSpace(request.PreferredWebAppName))
        {
            ai = TryKnownMappingByWebApp(request.PreferredWebAppName, warnings);
        }

        if (ai is null)
        {
            ai = TryKnownMappingByPlan(planName, warnings);
        }

        return new ResolvedTarget
        {
            RequestedKind = TargetKind.AppServicePlan,
            SubscriptionId = subscriptionId,
            ResourceGroup = rg,
            PlanResourceId = plan.Id.ToString(),
            PlanName = plan.Data.Name,
            WebAppNames = sites.Select(s => s.Data.Name).ToList(),
            WebAppResourceIds = sites.Select(s => s.Id.ToString()).ToList(),
            PrimaryWebAppName = primary?.Data.Name ?? request.PreferredWebAppName,
            PrimaryWebAppResourceId = primary?.Id.ToString(),
            AppInsightsResourceId = ai?.ResourceId,
            AppInsightsName = ai?.Name,
            AppInsightsAppId = ai?.AppId,
            Warnings = warnings
        };
    }

    private async Task<(string? ResourceId, string? Name, string? AppId)?> ResolvePreferredAppInsightsAsync(
        AnalysisRequest request,
        List<string> warnings,
        CancellationToken ct)
    {
        var known = _options.KnownAppInsights.FirstOrDefault(k =>
            (!string.IsNullOrWhiteSpace(request.PreferredAppInsightsName) &&
             (string.Equals(k.ResourceName, request.PreferredAppInsightsName, StringComparison.OrdinalIgnoreCase) ||
              string.Equals(k.LogicalName, request.PreferredAppInsightsName, StringComparison.OrdinalIgnoreCase))) ||
            (!string.IsNullOrWhiteSpace(request.PreferredAppInsightsResourceId) &&
             string.Equals(k.ResourceId, request.PreferredAppInsightsResourceId, StringComparison.OrdinalIgnoreCase)));

        if (!string.IsNullOrWhiteSpace(request.PreferredAppInsightsResourceId))
        {
            try
            {
                var arm = _credentials.CreateArmClient();
                var component = arm.GetApplicationInsightsComponentResource(
                    new ResourceIdentifier(request.PreferredAppInsightsResourceId));
                var response = await component.GetAsync(ct).ConfigureAwait(false);
                return (response.Value.Id.ToString(), response.Value.Data.Name, response.Value.Data.AppId);
            }
            catch (Exception ex)
            {
                warnings.Add($"Could not load preferred App Insights by resource id: {ex.Message}");
                _logger?.LogWarning(ex, "Preferred App Insights resource id resolve failed");
                if (known is not null)
                {
                    return (known.ResourceId, known.ResourceName ?? known.LogicalName, known.AppId);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(request.PreferredAppInsightsName))
        {
            // Search the request RG first, then fall back to known mapping.
            try
            {
                var rgName = request.ResourceGroup ?? _options.DefaultResourceGroup;
                if (!string.IsNullOrWhiteSpace(rgName))
                {
                    var arm = _credentials.CreateArmClient();
                    var rgResource = arm.GetResourceGroupResource(
                        new ResourceIdentifier(AzureResourceId.ResourceGroup(request.SubscriptionId, rgName)));
                    await foreach (var c in rgResource.GetApplicationInsightsComponents().GetAllAsync(cancellationToken: ct))
                    {
                        if (c.Data.Name.Equals(request.PreferredAppInsightsName, StringComparison.OrdinalIgnoreCase))
                        {
                            return (c.Id.ToString(), c.Data.Name, c.Data.AppId);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"Preferred App Insights name lookup in RG failed: {ex.Message}");
            }

            if (known is not null)
            {
                return (known.ResourceId, known.ResourceName ?? known.LogicalName, known.AppId);
            }

            try
            {
                var arm = _credentials.CreateArmClient();
                var subscription = arm.GetSubscriptionResource(
                    new ResourceIdentifier($"/subscriptions/{request.SubscriptionId}"));
                await foreach (var c in subscription.GetApplicationInsightsComponentsAsync(ct).ConfigureAwait(false))
                {
                    if (c.Data.Name.Equals(request.PreferredAppInsightsName, StringComparison.OrdinalIgnoreCase))
                    {
                        return (c.Id.ToString(), c.Data.Name, c.Data.AppId);
                    }
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"Subscription-wide preferred App Insights lookup failed: {ex.Message}");
            }

            // Name may live in another RG — try ARM get via known-style path from subscription browse isn't here;
            // surface a clear warning so the UI can pass ResourceId.
            warnings.Add(
                $"Preferred App Insights `{request.PreferredAppInsightsName}` was not resolved. " +
                "Pass the full resource id or add a KnownAppInsights mapping.");
        }

        return null;
    }

    private async Task<ResolvedTarget> ResolveFromWebAppAsync(
        ResourceGroupResource rgResource,
        string subscriptionId,
        string rg,
        string appName,
        List<string> warnings,
        CancellationToken ct)
    {
        var site = await FindWebAppAsync(rgResource, appName, ct).ConfigureAwait(false)
                   ?? throw new InvalidOperationException($"Web app `{appName}` not found in {rg}.");

        string? planId = site.Data.AppServicePlanId?.ToString();
        string? planName = planId is null ? null : planId.Split('/').Last();

        var ai = await ResolveAppInsightsForSiteAsync(site, warnings, ct).ConfigureAwait(false)
                 ?? TryKnownMappingByWebApp(appName, warnings);

        return new ResolvedTarget
        {
            RequestedKind = TargetKind.WebApp,
            SubscriptionId = subscriptionId,
            ResourceGroup = rg,
            PlanResourceId = planId,
            PlanName = planName,
            WebAppNames = [site.Data.Name],
            WebAppResourceIds = [site.Id.ToString()],
            PrimaryWebAppName = site.Data.Name,
            PrimaryWebAppResourceId = site.Id.ToString(),
            AppInsightsResourceId = ai?.ResourceId,
            AppInsightsName = ai?.Name,
            AppInsightsAppId = ai?.AppId,
            Warnings = warnings
        };
    }

    private async Task<ResolvedTarget> ResolveFromAppInsightsAsync(
        ResourceGroupResource rgResource,
        string subscriptionId,
        string rg,
        string aiName,
        List<string> warnings,
        CancellationToken ct)
    {
        var known = _options.KnownAppInsights.FirstOrDefault(k =>
            string.Equals(k.ResourceName, aiName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(k.LogicalName, aiName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(k.AppId, aiName, StringComparison.OrdinalIgnoreCase));

        ApplicationInsightsComponentResource? component = null;
        try
        {
            await foreach (var c in rgResource.GetApplicationInsightsComponents().GetAllAsync(cancellationToken: ct))
            {
                if (c.Data.Name.Equals(aiName, StringComparison.OrdinalIgnoreCase))
                {
                    component = c;
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Could not list App Insights in RG (will use known map if present): {ex.Message}");
            _logger?.LogWarning(ex, "App Insights list failed");
        }

        var appId = component?.Data.AppId ?? known?.AppId;
        var resourceId = component?.Id.ToString() ?? known?.ResourceId;
        var name = component?.Data.Name ?? known?.ResourceName ?? aiName;

        if (string.IsNullOrWhiteSpace(appId) && string.IsNullOrWhiteSpace(resourceId))
        {
            throw new InvalidOperationException(
                $"Application Insights `{aiName}` not found in RG and no KnownAppInsights mapping matched.");
        }

        return new ResolvedTarget
        {
            RequestedKind = TargetKind.AppInsights,
            SubscriptionId = subscriptionId,
            ResourceGroup = rg,
            AppInsightsResourceId = resourceId,
            AppInsightsName = name,
            AppInsightsAppId = appId,
            WebAppNames = known?.WebAppName is null ? [] : [known.WebAppName],
            PlanName = known?.PlanName,
            Warnings = warnings
        };
    }

    private async Task<(string? ResourceId, string? Name, string? AppId)?> ResolveAppInsightsForSiteAsync(
        WebSiteResource site,
        List<string> warnings,
        CancellationToken ct)
    {
        try
        {
            var settings = await site.GetApplicationSettingsAsync(ct).ConfigureAwait(false);
            string? connection = null;
            string? ik = null;

            if (settings.Value.Properties is not null)
            {
                foreach (var kv in settings.Value.Properties)
                {
                    if (kv.Key.Equals("APPLICATIONINSIGHTS_CONNECTION_STRING", StringComparison.OrdinalIgnoreCase) ||
                        kv.Key.Equals("ApplicationInsightsConnectionString", StringComparison.OrdinalIgnoreCase))
                    {
                        connection = kv.Value;
                    }

                    if (kv.Key.Equals("APPINSIGHTS_INSTRUMENTATIONKEY", StringComparison.OrdinalIgnoreCase) ||
                        kv.Key.Equals("APPINSIGHTS_INSTRUMENTATION_KEY", StringComparison.OrdinalIgnoreCase))
                    {
                        ik = kv.Value;
                    }
                }
            }

            // Never log connection/IK values — only whether present.
            _logger?.LogInformation(
                "App Insights settings on {App}: connectionString={HasCs}, instrumentationKey={HasIk}",
                site.Data.Name,
                !string.IsNullOrWhiteSpace(connection),
                !string.IsNullOrWhiteSpace(ik));

            var known = TryKnownMappingByWebApp(site.Data.Name, warnings);
            if (known is not null)
            {
                return known;
            }

            if (!string.IsNullOrWhiteSpace(connection) || !string.IsNullOrWhiteSpace(ik))
            {
                warnings.Add(
                    "Web app references Application Insights via app settings, but resource match by secret is disabled for safety. " +
                    "Add a KnownAppInsights mapping (appId/resourceId) in appsettings.json.");
            }
            else
            {
                warnings.Add($"No Application Insights app settings found on `{site.Data.Name}`.");
            }
        }
        catch (RequestFailedException ex)
        {
            warnings.Add($"Could not read app settings for `{site.Data.Name}`: {ex.Message}");
        }

        return null;
    }

    private (string? ResourceId, string? Name, string? AppId)? TryKnownMappingByPlan(string planName, List<string> warnings)
    {
        var known = _options.KnownAppInsights.FirstOrDefault(k =>
            string.Equals(k.PlanName, planName, StringComparison.OrdinalIgnoreCase));
        if (known is null)
        {
            warnings.Add($"No KnownAppInsights mapping for plan `{planName}`.");
            return null;
        }

        return (known.ResourceId, known.ResourceName ?? known.LogicalName, known.AppId);
    }

    private (string? ResourceId, string? Name, string? AppId)? TryKnownMappingByWebApp(string webAppName, List<string> warnings)
    {
        var known = _options.KnownAppInsights.FirstOrDefault(k =>
            string.Equals(k.WebAppName, webAppName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(k.ResourceName, webAppName, StringComparison.OrdinalIgnoreCase));
        if (known is null)
        {
            return null;
        }

        return (known.ResourceId, known.ResourceName ?? known.LogicalName, known.AppId);
    }

    private async Task<WebSiteResource?> FindWebAppOnPlanAcrossSubscriptionAsync(
        string subscriptionId,
        string planResourceId,
        string planName,
        string webAppName,
        List<string> warnings,
        CancellationToken ct)
    {
        try
        {
            var arm = _credentials.CreateArmClient();
            var subscription = arm.GetSubscriptionResource(
                new ResourceIdentifier($"/subscriptions/{subscriptionId}"));
            await foreach (var site in subscription.GetWebSitesAsync(cancellationToken: ct).ConfigureAwait(false))
            {
                if (!site.Data.Name.Equals(webAppName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var serverFarmId = site.Data.AppServicePlanId?.ToString() ?? string.Empty;
                if (serverFarmId.Equals(planResourceId, StringComparison.OrdinalIgnoreCase) ||
                    serverFarmId.EndsWith($"/{planName}", StringComparison.OrdinalIgnoreCase))
                {
                    return site;
                }
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"Subscription-wide web app lookup failed: {ex.Message}");
            _logger?.LogWarning(ex, "FindWebAppOnPlanAcrossSubscription failed");
        }

        return null;
    }

    private static async Task<AppServicePlanResource?> FindPlanAsync(
        ResourceGroupResource rgResource, string planName, CancellationToken ct)
    {
        await foreach (var plan in rgResource.GetAppServicePlans().GetAllAsync(cancellationToken: ct))
        {
            if (plan.Data.Name.Equals(planName, StringComparison.OrdinalIgnoreCase))
            {
                return plan;
            }
        }

        return null;
    }

    private static async Task<WebSiteResource?> FindWebAppAsync(
        ResourceGroupResource rgResource, string appName, CancellationToken ct)
    {
        await foreach (var site in rgResource.GetWebSites().GetAllAsync(cancellationToken: ct))
        {
            if (site.Data.Name.Equals(appName, StringComparison.OrdinalIgnoreCase))
            {
                return site;
            }
        }

        return null;
    }
}
