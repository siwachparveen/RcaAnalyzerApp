using Engagifii.RcaAnalyzer.Domain;

namespace Engagifii.RcaAnalyzer.Web.Services;

/// <summary>
/// Presentation-only mapping from <see cref="RcaReport"/> to UI sections.
/// Does not invent telemetry, confidence scores, or RCA conclusions.
/// </summary>
public static class RcaReportPresenter
{
    public sealed record EvidenceStatus(string Label, string CssClass);

    public sealed record FindingPresentation(
        string Conclusion,
        string Why,
        string? TechnicalIndication,
        EvidenceStatus Status,
        Finding? Source);

    public sealed record AssessmentRow(string Label, string Value);

    public sealed record EvidenceGroup(string Title, IReadOnlyList<string> Items);

    public sealed record ContributorRow(
        string Name,
        string Impact,
        string Evidence,
        int Count,
        double TotalDurationMs,
        double P95DurationMs,
        double MaxDurationMs,
        double ShareOfTotalDurationPct,
        double AvgUnexplainedPct,
        ApiClassification Classification,
        string? SampleUrl);

    public sealed record MetaChip(string Text);

    public sealed record ResourceBadge(string Label, string CssClass);

    public sealed record TimelineSpike(
        DateTimeOffset? StartUtc,
        DateTimeOffset? PeakUtc,
        DateTimeOffset? RecoveryUtc,
        string? PeakMetricName,
        double? PeakValue);

    public static EvidenceStatus MapStatus(Confidence? confidence, bool insufficientTelemetry)
    {
        if (insufficientTelemetry || confidence is null or Confidence.NotAvailable)
        {
            return new EvidenceStatus("Insufficient evidence", "status-insufficient");
        }

        return confidence.Value switch
        {
            Confidence.Confirmed => new EvidenceStatus("Confirmed", "status-confirmed"),
            Confidence.StronglySupported => new EvidenceStatus("High confidence", "status-high"),
            Confidence.Amplifier => new EvidenceStatus("Likely", "status-likely"),
            Confidence.RecoveryMechanism => new EvidenceStatus("Likely", "status-likely"),
            Confidence.NotProven => new EvidenceStatus("Suspected", "status-suspected"),
            _ => new EvidenceStatus("Assessment available", "status-neutral")
        };
    }

    public static Finding? SelectPrimaryFinding(RcaReport report) =>
        report.Findings
            .OrderBy(f => ConfidenceRank(f.Confidence))
            .ThenBy(f => f.Id.Contains("primary", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .FirstOrDefault();

    public static ApiRankingRow? SelectPrimaryApi(RcaReport report)
    {
        var primary = report.TopApis.FirstOrDefault(a => a.Classification == ApiClassification.PrimarySuspect);
        return primary ?? report.TopApis.FirstOrDefault();
    }

    public static FindingPresentation BuildFinding(RcaReport report)
    {
        var insufficient = report.TopApis.Count == 0;
        var finding = SelectPrimaryFinding(report);
        var api = SelectPrimaryApi(report);
        var status = MapStatus(finding?.Confidence, insufficient);

        if (insufficient)
        {
            return new FindingPresentation(
                "Insufficient request telemetry to identify a primary contributor.",
                "No eligible API ranking rows were returned for the selected window.",
                report.FinalConclusion,
                status,
                finding);
        }

        if (finding is null && api is null)
        {
            return new FindingPresentation(
                "No dominant cause identified.",
                report.ExecutiveSummary,
                report.FinalConclusion,
                MapStatus(Confidence.NotAvailable, false),
                null);
        }

        var shortName = ShortApiName(api?.Name ?? finding!.Title);
        var conclusion = api is not null
            ? $"{shortName} is the primary contributor to the runtime spike."
            : finding!.Title;

        var why = api is not null
            ? $"{shortName} represents {api.ShareOfTotalDurationPct:0.0}% of eligible request duration across {api.Count} calls" +
              (api.AvgUnexplainedPct > 0
                  ? $", with approximately {api.AvgUnexplainedPct:0.0}% classified as unexplained/in-process time."
                  : ".")
            : finding!.Summary;

        var technical = PreferTechnicalIndication(finding?.Summary, report.FinalConclusion, api);

        return new FindingPresentation(conclusion, why, technical, status, finding);
    }

    public static IReadOnlyList<AssessmentRow> BuildAssessment(RcaReport report)
    {
        var finding = SelectPrimaryFinding(report);
        var api = SelectPrimaryApi(report);
        var rows = new List<AssessmentRow>();

        rows.Add(new AssessmentRow(
            "Evidence strength",
            finding is null
                ? (report.TopApis.Count == 0 ? "Insufficient" : "Available")
                : finding.Confidence switch
                {
                    Confidence.Confirmed => "Strong",
                    Confidence.StronglySupported => "Strong",
                    Confidence.Amplifier or Confidence.RecoveryMechanism => "Moderate",
                    Confidence.NotProven => "Weak",
                    _ => "Insufficient"
                }));

        var hasMetricPeak = report.Metrics.Any(m => m.PeakAtUtc.HasValue);
        var hasTimeline = report.Timeline.Count > 0;
        rows.Add(new AssessmentRow(
            "Correlation",
            hasMetricPeak && (api is not null || hasTimeline)
                ? "Strong"
                : hasMetricPeak || hasTimeline
                    ? "Moderate"
                    : "Limited"));

        rows.Add(new AssessmentRow(
            "Alternative explanations",
            report.CompetingCandidates.Count.ToString()));

        var hasKql = report.Evidence.Any(e => e.Kind.Equals("kql", StringComparison.OrdinalIgnoreCase));
        var hasRequests = report.TopApis.Count > 0;
        var hasMetrics = report.Metrics.Count > 0;
        rows.Add(new AssessmentRow(
            "Telemetry coverage",
            hasRequests && hasMetrics && hasKql
                ? "Good"
                : hasRequests || hasMetrics
                    ? "Partial"
                    : "Limited"));

        var status = MapStatus(finding?.Confidence, report.TopApis.Count == 0);
        rows.Add(new AssessmentRow("Overall assessment", status.Label));

        return rows;
    }

    public static IReadOnlyList<EvidenceGroup> BuildEvidenceGroups(RcaReport report)
    {
        var groups = new List<EvidenceGroup>();
        var api = SelectPrimaryApi(report);
        var finding = SelectPrimaryFinding(report);

        var requestItems = new List<string>();
        if (api is not null)
        {
            requestItems.Add($"{ShortApiName(api.Name)} accounts for {api.ShareOfTotalDurationPct:0.0}% of eligible duration.");
            requestItems.Add($"{api.Count} {ShortApiName(api.Name)} requests were observed.");
            if (api.P95DurationMs > 0)
            {
                requestItems.Add($"P95 duration was {api.P95DurationMs:0} ms (max {api.MaxDurationMs:0} ms).");
            }
        }

        foreach (var f in report.Findings.Where(f =>
                     f.Confidence is Confidence.Confirmed or Confidence.StronglySupported &&
                     !ReferenceEquals(f, finding)))
        {
            // Skip tenant/concurrency — those get their own groups when possible.
            if (f.Id.Contains("tenant", StringComparison.OrdinalIgnoreCase) ||
                f.Id.Contains("concurrency", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            requestItems.Add($"{f.Title}: {TrimSentence(f.Summary)}");
        }

        if (requestItems.Count > 0)
        {
            groups.Add(new EvidenceGroup("Request evidence", requestItems));
        }

        var concurrencyItems = new List<string>();
        if (report.Concurrency is { MaxOverallConcurrent: > 0 } c)
        {
            concurrencyItems.Add($"Maximum concurrency reached {c.MaxOverallConcurrent}.");
            if (c.MaxOverallAtUtc is not null)
            {
                concurrencyItems.Add($"Peak overlapping requests at {TimeZoneUtil.FormatDual(c.MaxOverallAtUtc.Value)}.");
            }
        }

        foreach (var f in report.Findings.Where(f => f.Id.Contains("concurrency", StringComparison.OrdinalIgnoreCase)))
        {
            concurrencyItems.Add(TrimSentence(f.Summary));
        }

        if (concurrencyItems.Count > 0)
        {
            groups.Add(new EvidenceGroup("Concurrency evidence", concurrencyItems.Distinct().ToList()));
        }

        var tenantItems = new List<string>();
        if (report.TenantAttributionAvailable && report.Tenants.Count > 0)
        {
            var top = report.Tenants.OrderByDescending(t => t.TotalDurationMs).First();
            tenantItems.Add($"Tenant attribution available ({top.Source}). Top: {top.TenantKey} ({top.RequestCount} requests).");
        }

        foreach (var f in report.Findings.Where(f => f.Id.Contains("tenant", StringComparison.OrdinalIgnoreCase)))
        {
            tenantItems.Add(TrimSentence(f.Summary));
        }

        if (tenantItems.Count > 0)
        {
            groups.Add(new EvidenceGroup("Tenant evidence", tenantItems.Distinct().ToList()));
        }

        if (report.SqlFindings.Count > 0)
        {
            groups.Add(new EvidenceGroup(
                "SQL evidence",
                report.SqlFindings.Select(s => $"{s.Fingerprint}: {s.Summary} (n={s.SampleCount})").ToList()));
        }

        var telemetryItems = report.Evidence
            .Where(e => e.Kind.Equals("kql", StringComparison.OrdinalIgnoreCase))
            .Select(e => $"{Capitalize(e.Description)} analyzed.")
            .Distinct()
            .ToList();
        if (telemetryItems.Count > 0)
        {
            groups.Add(new EvidenceGroup("Telemetry validation", telemetryItems));
        }

        // Fall back to flat list if nothing grouped.
        if (groups.Count == 0 && report.Evidence.Count > 0)
        {
            groups.Add(new EvidenceGroup(
                "Evidence",
                report.Evidence.Where(e => !string.IsNullOrWhiteSpace(e.Description))
                    .Select(e => e.Description)
                    .Take(10)
                    .ToList()));
        }

        return groups;
    }

    public static IReadOnlyList<ContributorRow> BuildContributors(RcaReport report, int take = 5) =>
        report.TopApis.Take(take).Select(a => new ContributorRow(
            a.Name,
            ImpactFromShare(a.ShareOfTotalDurationPct),
            $"{a.ShareOfTotalDurationPct:0.0}%",
            a.Count,
            a.TotalDurationMs,
            a.P95DurationMs,
            a.MaxDurationMs,
            a.ShareOfTotalDurationPct,
            a.AvgUnexplainedPct,
            a.Classification,
            a.SampleUrl)).ToList();

    public static IReadOnlyList<MetaChip> BuildMetadata(RcaReport report)
    {
        var chips = new List<MetaChip>();
        var requestCount = report.TopApis.Sum(a => a.Count);
        if (requestCount > 0)
        {
            chips.Add(new MetaChip($"{requestCount:N0} requests analyzed"));
        }

        var api = SelectPrimaryApi(report);
        if (api is not null)
        {
            chips.Add(new MetaChip($"{api.Count:N0} {ShortApiName(api.Name)} calls"));
        }

        if (report.Concurrency is { MaxOverallConcurrent: > 0 } c)
        {
            chips.Add(new MetaChip($"{c.MaxOverallConcurrent} max concurrency"));
        }

        var duration = report.Request.EndUtc - report.Request.StartUtc;
        chips.Add(new MetaChip(FormatDuration(duration)));

        if (!string.IsNullOrWhiteSpace(report.GeneratedAtUtc))
        {
            chips.Add(new MetaChip($"Generated {report.GeneratedAtUtc}"));
        }

        return chips;
    }

    public static IReadOnlyList<ResourceBadge> BuildResourceBadges(RcaReport report)
    {
        var badges = new List<ResourceBadge>();
        var name = string.Join(" ", new[]
        {
            report.Target.PlanName,
            report.Target.PrimaryWebAppName,
            report.Target.AppInsightsName,
            report.Request.TargetResourceIdOrName,
            report.Target.ResourceGroup
        }.Where(s => !string.IsNullOrWhiteSpace(s)));

        var env = InferEnvironment(name);
        if (env is not null)
        {
            badges.Add(new ResourceBadge(env, "badge-env"));
        }

        badges.Add(new ResourceBadge(TargetKindLabel(report.Request.TargetKind), "badge-kind"));
        return badges;
    }

    public static TimelineSpike? BuildSpike(RcaReport report)
    {
        var cpu = report.Metrics.FirstOrDefault(m =>
            m.Name.Contains("cpu", StringComparison.OrdinalIgnoreCase) && m.PeakAtUtc.HasValue);
        var mem = report.Metrics.FirstOrDefault(m =>
            m.Name.Contains("memory", StringComparison.OrdinalIgnoreCase) && m.PeakAtUtc.HasValue);
        var peakMetric = cpu ?? mem ?? report.Metrics.FirstOrDefault(m => m.PeakAtUtc.HasValue);

        if (peakMetric?.PeakAtUtc is null && report.Timeline.Count == 0)
        {
            return null;
        }

        DateTimeOffset? peak = peakMetric?.PeakAtUtc;
        DateTimeOffset? start = null;
        DateTimeOffset? recovery = null;

        if (peak is not null)
        {
            // Approximate context from analysis window around the metric peak — labeled as estimated bounds.
            var windowStart = report.Request.StartUtc;
            var windowEnd = report.Request.EndUtc;
            start = peak.Value > windowStart ? windowStart : peak;
            recovery = peak.Value < windowEnd ? windowEnd : peak;
        }
        else if (report.Timeline.Count > 0)
        {
            start = report.Timeline.Min(t => t.TimestampUtc);
            peak = report.Timeline.OrderByDescending(t =>
                    t.Category?.Contains("peak", StringComparison.OrdinalIgnoreCase) == true ||
                    t.Title.Contains("peak", StringComparison.OrdinalIgnoreCase)
                        ? 1
                        : 0)
                .ThenBy(t => t.TimestampUtc)
                .First().TimestampUtc;
            recovery = report.Timeline.Max(t => t.TimestampUtc);
        }

        return new TimelineSpike(start, peak, recovery, peakMetric?.Name, peakMetric?.PeakValue);
    }

    public static string ShortApiName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Unknown API";
        }

        var trimmed = name.Trim();
        var slash = trimmed.LastIndexOf('/');
        if (slash >= 0 && slash < trimmed.Length - 1)
        {
            return trimmed[(slash + 1)..];
        }

        return trimmed;
    }

    public static string TargetKindLabel(TargetKind kind) => kind switch
    {
        TargetKind.AppServicePlan => "App Service Plan",
        TargetKind.WebApp => "Web App",
        TargetKind.AppInsights => "App Insights",
        _ => kind.ToString()
    };

    public static string FormatDuration(TimeSpan duration)
    {
        if (duration.TotalHours >= 1)
        {
            var hours = duration.TotalHours;
            return Math.Abs(hours - Math.Round(hours)) < 0.05
                ? $"{Math.Round(hours):0} hour analysis window"
                : $"{hours:0.#} hour analysis window";
        }

        if (duration.TotalMinutes >= 1)
        {
            return $"{Math.Round(duration.TotalMinutes):0} min analysis window";
        }

        return $"{Math.Max(1, (int)duration.TotalSeconds)} sec analysis window";
    }

    private static string ImpactFromShare(double share) =>
        share >= 40 ? "High" : share >= 15 ? "Medium" : "Low";

    private static int ConfidenceRank(Confidence c) => c switch
    {
        Confidence.Confirmed => 0,
        Confidence.StronglySupported => 1,
        Confidence.Amplifier => 2,
        Confidence.RecoveryMechanism => 3,
        Confidence.NotProven => 4,
        _ => 5
    };

    private static string? PreferTechnicalIndication(string? summary, string? conclusion, ApiRankingRow? api)
    {
        if (!string.IsNullOrWhiteSpace(summary))
        {
            // Prefer the interpretive clause after quantitative facts when present.
            var idx = summary.IndexOf("High unexplained", StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                idx = summary.IndexOf("indicates", StringComparison.OrdinalIgnoreCase);
            }

            if (idx >= 0)
            {
                return TrimSentence(summary[idx..]);
            }

            if (api is null)
            {
                return TrimSentence(summary);
            }
        }

        if (api is { AvgUnexplainedPct: >= 60 })
        {
            return
                $"The evidence points toward in-process work rather than dependency wait alone " +
                $"(≈{api.AvgUnexplainedPct:0.0}% unexplained duration).";
        }

        return string.IsNullOrWhiteSpace(conclusion) ? null : TrimSentence(conclusion);
    }

    private static string? InferEnvironment(string name)
    {
        if (name.Contains("preprod", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("pre-prod", StringComparison.OrdinalIgnoreCase))
        {
            return "PREPROD";
        }

        if (name.Contains("production", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("-prod-", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("_prod_", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith("-prod", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith("_prod", StringComparison.OrdinalIgnoreCase))
        {
            return "PRODUCTION";
        }

        if (ContainsToken(name, "qa"))
        {
            return "QA";
        }

        if (ContainsToken(name, "dev"))
        {
            return "DEV";
        }

        if (ContainsToken(name, "test"))
        {
            return "TEST";
        }

        return null;
    }

    private static bool ContainsToken(string name, string token)
    {
        var parts = name.Split(['-', '_', '.', ' ', '/'], StringSplitOptions.RemoveEmptyEntries);
        return parts.Any(p => p.Equals(token, StringComparison.OrdinalIgnoreCase));
    }

    private static string TrimSentence(string value)
    {
        var s = value.Trim();
        if (s.Length > 280)
        {
            s = s[..277].TrimEnd() + "…";
        }

        return s;
    }

    private static string Capitalize(string value) =>
        string.IsNullOrWhiteSpace(value)
            ? value
            : char.ToUpperInvariant(value[0]) + value[1..];
}
