using Engagifii.RcaAnalyzer.Application.Abstractions;
using Engagifii.RcaAnalyzer.Application.Analyzers;
using Engagifii.RcaAnalyzer.Application.Playbooks;
using Engagifii.RcaAnalyzer.Domain;
using Microsoft.Extensions.Logging;

namespace Engagifii.RcaAnalyzer.Application;

public sealed class AnalysisOrchestrator
{
    private readonly IResourceResolver _resolver;
    private readonly IMetricsClient _metrics;
    private readonly IAppInsightsClient _appInsights;
    private readonly IReadOnlyList<IPlaybook> _playbooks;
    private readonly ILogger<AnalysisOrchestrator>? _logger;

    public AnalysisOrchestrator(
        IResourceResolver resolver,
        IMetricsClient metrics,
        IAppInsightsClient appInsights,
        IEnumerable<IPlaybook>? playbooks = null,
        ILogger<AnalysisOrchestrator>? logger = null)
    {
        _resolver = resolver;
        _metrics = metrics;
        _appInsights = appInsights;
        _logger = logger;
        _playbooks = (playbooks ?? DefaultPlaybooks()).ToList();
    }

    public static IEnumerable<IPlaybook> DefaultPlaybooks() =>
    [
        new CrmUpdateOrderSequencePlaybook(),
        new AuthGetAllRolesPlaybook(),
        new GenericHeavyApiPlaybook()
    ];

    public async Task<RcaReport> AnalyzeAsync(AnalysisRequest request, CancellationToken cancellationToken = default)
    {
        _logger?.LogInformation("Resolving target {Kind} {Name}", request.TargetKind, request.TargetResourceIdOrName);
        var target = await _resolver.ResolveAsync(request, cancellationToken).ConfigureAwait(false);

        _logger?.LogInformation("Pulling metrics");
        var metrics = await _metrics.GetMetricsAsync(target, request.StartUtc, request.EndUtc, cancellationToken)
            .ConfigureAwait(false);

        _logger?.LogInformation("Querying Application Insights");
        var (requests, dependencies, exceptions, evidence) =
            await _appInsights.QueryWindowAsync(target, request, cancellationToken).ConfigureAwait(false);

        var dataset = new AnalysisDataset
        {
            Request = request,
            Target = target,
            Metrics = metrics,
            Requests = requests,
            Dependencies = dependencies,
            Exceptions = exceptions,
            Evidence = evidence
        };

        return BuildReport(dataset);
    }

    /// <summary>
    /// Offline path for unit tests / fixtures — skips Azure calls.
    /// </summary>
    public RcaReport BuildReport(AnalysisDataset dataset)
    {
        var (gaps, gapsByOp) = GapAnalyzer.Analyze(dataset.Requests, dataset.Dependencies);
        var topApis = ApiRankingAnalyzer.Rank(dataset.Requests, gapsByOp).ToList();
        var competing = ApiRankingAnalyzer.CompetingCandidates(topApis);

        var triggerRequests = TenantAnalyzer.SelectTriggerRequests(dataset.Requests, topApis);
        var (tenants, _) = TenantAnalyzer.Analyze(dataset.Requests);
        var tenantAvailableOnTrigger = TenantAnalyzer.HasAttribution(triggerRequests);

        var concurrency = ConcurrencyAnalyzer.Analyze(
            dataset.Requests.Where(r => r.Classification != ApiClassification.LongLivedConnection).ToList());
        var sql = SqlFingerprintAnalyzer.Analyze(dataset.Dependencies);
        var metricSnaps = MetricsAnalyzer.Summarize(dataset.Metrics);

        var context = new AnalysisContext
        {
            TopApis = topApis,
            Tenants = tenants,
            TenantAttributionAvailable = tenantAvailableOnTrigger,
            Concurrency = concurrency,
            SqlFindings = sql,
            GapSamples = gaps,
            Metrics = metricSnaps,
            CompetingCandidates = competing
        };

        var findings = _playbooks.SelectMany(p => p.Evaluate(dataset, context)).ToList();

        // Align PrimarySuspect / timeline with playbook conclusions when present.
        var playbookApiHint = ResolvePlaybookApiHint(findings);
        if (!string.IsNullOrWhiteSpace(playbookApiHint))
        {
            ApiRankingAnalyzer.PromotePrimarySuspectByName(topApis, playbookApiHint);
        }

        var timeline = TimelineBuilder.Build(metricSnaps, topApis, dataset.Requests, dataset.Exceptions);
        var actions = BuildRecommendations(findings, context);
        var conclusion = BuildConclusion(findings, topApis);
        var summary = BuildExecutiveSummary(dataset, context, findings, conclusion);

        var warnings = new List<string>(dataset.Target.Warnings);
        warnings.AddRange(TimeZoneUtil.BuildTimezoneWarnings(
            dataset.Request.StartUtc.ToString("o"),
            dataset.Request.EndUtc.ToString("o"),
            dataset.Request.DisplayTimeZone,
            dataset.Request.StartUtc,
            dataset.Request.EndUtc));

        if (dataset.Requests.Count == 0)
        {
            warnings.Add("No request telemetry in window — check timezone and App Insights mapping.");
        }

        if (metricSnaps.Any(m => m.Incomplete))
        {
            warnings.Add("One or more metric series are incomplete or empty.");
        }

        if (tenants.Count > 0 && !tenantAvailableOnTrigger)
        {
            warnings.Add(
                "Tenant fields appear elsewhere in the window, but NOT on the primary trigger API — treated as NOT AVAILABLE for RCA attribution.");
        }

        return new RcaReport
        {
            GeneratedAtUtc = DateTimeOffset.UtcNow.ToString("o"),
            Request = dataset.Request,
            Target = dataset.Target,
            ExecutiveSummary = summary,
            FinalConclusion = conclusion,
            ScopeNotes =
            [
                $"Target: {dataset.Request.TargetKind} `{dataset.Request.TargetResourceIdOrName}`",
                $"Resolved plan: {dataset.Target.PlanName ?? "(n/a)"}",
                $"Resolved web app(s): {(dataset.Target.WebAppNames.Count == 0 ? "(n/a)" : string.Join(", ", dataset.Target.WebAppNames))}",
                $"App Insights: {dataset.Target.AppInsightsName ?? dataset.Target.AppInsightsAppId ?? "(n/a)"}",
                $"Window: {TimeZoneUtil.FormatDual(dataset.Request.StartUtc)} → {TimeZoneUtil.FormatDual(dataset.Request.EndUtc)}",
                $"Display TZ: {dataset.Request.DisplayTimeZone}"
            ],
            Timeline = timeline,
            Metrics = metricSnaps,
            TopApis = topApis,
            Tenants = tenants,
            TenantAttributionAvailable = tenantAvailableOnTrigger,
            Concurrency = concurrency,
            SqlFindings = sql,
            GapSamples = gaps,
            Exceptions = dataset.Exceptions.Take(50).ToList(),
            CompetingCandidates = competing,
            Findings = findings,
            RecommendedActions = actions,
            Evidence = dataset.Evidence,
            Warnings = warnings
        };
    }

    private static string? ResolvePlaybookApiHint(IReadOnlyList<Finding> findings)
    {
        if (findings.Any(f => f.PlaybookId == "PB-CRM-UpdateOrderSequence" && f.Id.Contains("primary", StringComparison.OrdinalIgnoreCase)))
        {
            return "UpdateOrderSequence";
        }

        if (findings.Any(f => f.PlaybookId == "PB-Auth-GetAllRoles" && f.Id.Contains("primary", StringComparison.OrdinalIgnoreCase)))
        {
            return "GetAllRoles";
        }

        return null;
    }

    private static string BuildConclusion(IReadOnlyList<Finding> findings, IReadOnlyList<ApiRankingRow> topApis)
    {
        var primary = findings.FirstOrDefault(f =>
            f.Confidence is Confidence.Confirmed or Confidence.StronglySupported &&
            f.Id.Contains("primary", StringComparison.OrdinalIgnoreCase));

        if (primary is not null)
        {
            return $"{primary.Title}: {primary.Summary}";
        }

        var top = topApis.FirstOrDefault(a => a.Classification != ApiClassification.LongLivedConnection);
        if (top is not null)
        {
            return
                $"Largest eligible API by total duration is {top.Name} " +
                $"({top.ShareOfTotalDurationPct:0.0}% share, count={top.Count}). No specialized playbook confirmed a root cause.";
        }

        return "Insufficient telemetry to conclude a primary trigger for this window.";
    }

    private static string BuildExecutiveSummary(
        AnalysisDataset dataset,
        AnalysisContext context,
        IReadOnlyList<Finding> findings,
        string conclusion)
    {
        var parts = new List<string>
        {
            $"Analysis of {dataset.Request.TargetKind} `{dataset.Request.TargetResourceIdOrName}` " +
            $"for {TimeZoneUtil.FormatDual(dataset.Request.StartUtc)} → {TimeZoneUtil.FormatDual(dataset.Request.EndUtc)}.",
            conclusion
        };

        var confirmed = findings.Where(f => f.Confidence == Confidence.Confirmed).Select(f => f.Title).ToList();
        var supported = findings.Where(f => f.Confidence == Confidence.StronglySupported).Select(f => f.Title).ToList();
        var notAvail = findings.Where(f => f.Confidence == Confidence.NotAvailable).Select(f => f.Title).ToList();

        if (confirmed.Count > 0)
        {
            parts.Add("PROVEN: " + string.Join("; ", confirmed) + ".");
        }

        if (supported.Count > 0)
        {
            parts.Add("STRONGLY SUPPORTED: " + string.Join("; ", supported) + ".");
        }

        if (notAvail.Count > 0)
        {
            parts.Add("NOT AVAILABLE: " + string.Join("; ", notAvail) + ".");
        }

        if (!context.TenantAttributionAvailable)
        {
            parts.Add("Tenant attribution is NOT AVAILABLE for this telemetry window.");
        }

        var competing = context.CompetingCandidates.Select(c => c.Name).Take(3).ToList();
        if (competing.Count > 0)
        {
            parts.Add("Excluded/competing noise: " + string.Join(", ", competing) + ".");
        }

        return string.Join("\n\n", parts);
    }

    private static IReadOnlyList<string> BuildRecommendations(IReadOnlyList<Finding> findings, AnalysisContext context)
    {
        var actions = new List<string>();

        if (findings.Any(f => f.PlaybookId == "PB-CRM-UpdateOrderSequence"))
        {
            actions.Add(
                "Replace client-side Find(Func) on TenantPositionMaster with a server-side filtered query (WHERE) before reordering.");
            actions.Add("Add/verify TenantId (or TenantCode) in CRM request customDimensions for future RCAs.");
            actions.Add("Review Auto-Heal settings if orphan Service Bus/SQL dependency trees appear without completed requests.");
        }

        if (findings.Any(f => f.PlaybookId == "PB-Auth-GetAllRoles"))
        {
            actions.Add(
                "Reduce GetAllRoles payload: trim EF Include graph; cache permissions; avoid loading full permission trees per call.");
            actions.Add("Add rate limiting / coalescing for concurrent GetAllRoles bursts from the same tenant.");
            actions.Add("Confirm portal timezone (IST vs UTC) whenever re-checking this incident.");
        }

        if (findings.Any(f => f.PlaybookId == "PB-Generic-HeavyApi"))
        {
            actions.Add("Profile the dominant API for CPU (dotTrace/Application Insights Profiler) during a controlled replay.");
        }

        if (context.CompetingCandidates.Any(c => c.Classification == ApiClassification.LongLivedConnection))
        {
            actions.Add("Ignore long-lived connections (/notify, SignalR 101) when ranking CPU drivers by total duration.");
        }

        if (actions.Count == 0)
        {
            actions.Add("Widen or shift the time window (± timezone) and re-run if telemetry looks empty.");
            actions.Add("Verify App Insights mapping for the selected plan/app.");
        }

        return actions;
    }
}
