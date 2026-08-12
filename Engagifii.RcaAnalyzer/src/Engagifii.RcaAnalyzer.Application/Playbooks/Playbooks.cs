using Engagifii.RcaAnalyzer.Application.Abstractions;
using Engagifii.RcaAnalyzer.Application.Analyzers;
using Engagifii.RcaAnalyzer.Domain;

namespace Engagifii.RcaAnalyzer.Application.Playbooks;

public sealed class CrmUpdateOrderSequencePlaybook : IPlaybook
{
    public string Id => "PB-CRM-UpdateOrderSequence";

    public IReadOnlyList<Finding> Evaluate(AnalysisDataset dataset, AnalysisContext context)
    {
        var findings = new List<Finding>();

        var apiHit = context.TopApis.Any(a =>
            a.Name.Contains("tenantposition/update/sequence", StringComparison.OrdinalIgnoreCase) ||
            a.Name.Contains("UpdateOrderSequence", StringComparison.OrdinalIgnoreCase) ||
            a.SampleUrl.Contains("tenantposition/update/sequence", StringComparison.OrdinalIgnoreCase));

        var sqlHit = context.SqlFindings.Any(s => s.Fingerprint == "TenantPositionMaster-full-scan");

        var orphanSb = dataset.Dependencies.Any(d =>
            (d.Type.Contains("ServiceBus", StringComparison.OrdinalIgnoreCase) ||
             d.Name.Contains("ServiceBus", StringComparison.OrdinalIgnoreCase) ||
             (d.Target?.Contains("servicebus", StringComparison.OrdinalIgnoreCase) ?? false)) &&
            (d.Name.Contains("crmtenantpositioncreated", StringComparison.OrdinalIgnoreCase) ||
             (d.Data?.Contains("crmtenantpositioncreated", StringComparison.OrdinalIgnoreCase) ?? false)));

        if (!apiHit && !sqlHit && !orphanSb)
        {
            return findings;
        }

        var confidence = sqlHit || apiHit ? Confidence.Confirmed : Confidence.StronglySupported;

        findings.Add(new Finding
        {
            Id = $"{Id}-primary",
            Title = "CRM UpdateOrderSequence full-table load",
            Summary =
                "Evidence matches the UpdateOrderSequence pattern: TenantPositionMaster SQL without WHERE and/or " +
                "tenantposition/update/sequence requests. This is consistent with client-side Find(Func) loading the full table, " +
                "with concurrency amplifying CPU/memory. " +
                (context.TenantAttributionAvailable
                    ? "Tenant attribution is available from telemetry."
                    : "TenantId is NOT AVAILABLE on CRM Application Insights customDimensions (do not invent tenants)."),
            Confidence = confidence,
            PlaybookId = Id,
            DisproofCriteria =
                "Disprove if the hot SQL includes a selective WHERE on TenantPositionMaster, or if another API exceeds " +
                "UpdateOrderSequence in eligible total duration during the same CPU peak.",
            EvidenceRefs = ["top-apis", "sql-findings", "concurrency"]
        });

        if (!context.TenantAttributionAvailable)
        {
            findings.Add(new Finding
            {
                Id = $"{Id}-tenant",
                Title = "Tenant attribution not available",
                Summary = "CRM App Insights window does not expose TenantId/TenantCode in customDimensions or URL for the hot requests.",
                Confidence = Confidence.NotAvailable,
                PlaybookId = Id,
                DisproofCriteria = "Disprove if customDimensions.TenantId appears on request telemetry for this app.",
                EvidenceRefs = ["tenants"]
            });
        }

        if (context.Concurrency.MaxOverallConcurrent >= 3)
        {
            findings.Add(new Finding
            {
                Id = $"{Id}-concurrency",
                Title = "Concurrency amplifier",
                Summary =
                    $"Max overlapping requests in window: {context.Concurrency.MaxOverallConcurrent}. " +
                    "Overlapping UpdateOrderSequence work amplifies CPU even when a single call is already expensive.",
                Confidence = Confidence.Amplifier,
                PlaybookId = Id,
                DisproofCriteria = "Disprove if max concurrency stays at 1 while CPU still peaks.",
                EvidenceRefs = ["concurrency"]
            });
        }

        return findings;
    }
}

public sealed class AuthGetAllRolesPlaybook : IPlaybook
{
    public string Id => "PB-Auth-GetAllRoles";

    public IReadOnlyList<Finding> Evaluate(AnalysisDataset dataset, AnalysisContext context)
    {
        var findings = new List<Finding>();

        var api = context.TopApis.FirstOrDefault(a =>
            a.Name.Contains("GetAllRoles", StringComparison.OrdinalIgnoreCase) ||
            a.SampleUrl.Contains("GetAllRoles", StringComparison.OrdinalIgnoreCase) ||
            a.Name.Contains("Policies/GetAllRoles", StringComparison.OrdinalIgnoreCase));

        if (api is null)
        {
            return findings;
        }

        var dominates = api.ShareOfTotalDurationPct >= 40 ||
                        api.Classification == ApiClassification.PrimarySuspect;
        var highUnexplained = api.AvgUnexplainedPct >= 60;
        var oom = dataset.Exceptions.Any(e =>
            (e.Type?.Contains("OutOfMemory", StringComparison.OrdinalIgnoreCase) ?? false) ||
            (e.Message?.Contains("OutOfMemory", StringComparison.OrdinalIgnoreCase) ?? false));

        if (!dominates && !highUnexplained)
        {
            return findings;
        }

        findings.Add(new Finding
        {
            Id = $"{Id}-primary",
            Title = "Auth GetAllRoles deep Include + in-process CPU",
            Summary =
                $"GetAllRoles accounts for {api.ShareOfTotalDurationPct:0.0}% of eligible total duration " +
                $"(count={api.Count}, p95={api.P95DurationMs:0}ms, avg unexplained={api.AvgUnexplainedPct:0.0}%). " +
                "High unexplained percentage indicates in-process work (deep Include / GetPermissions) rather than SQL wait alone." +
                (oom ? " OOM exceptions in the same window further support memory pressure from large graphs." : string.Empty),
            Confidence = highUnexplained && dominates ? Confidence.Confirmed : Confidence.StronglySupported,
            PlaybookId = Id,
            DisproofCriteria =
                "Disprove if dependency time explains most of GetAllRoles duration, or if another API owns the CPU peak window.",
            EvidenceRefs = ["top-apis", "gap-analysis", "exceptions"]
        });

        var tenantFromUrl = context.Tenants.Any(t => t.Source.Contains("url", StringComparison.OrdinalIgnoreCase));
        if (tenantFromUrl)
        {
            findings.Add(new Finding
            {
                Id = $"{Id}-tenant",
                Title = "Tenant from URL tenantCode",
                Summary = "Tenant activity derived from URL query tenantCode= (typical for Auth Policy APIs).",
                Confidence = Confidence.Confirmed,
                PlaybookId = Id,
                DisproofCriteria = "Disprove if tenantCode is absent from GetAllRoles URLs.",
                EvidenceRefs = ["tenants"]
            });
        }

        if (context.Concurrency.MaxOverallConcurrent >= 3)
        {
            findings.Add(new Finding
            {
                Id = $"{Id}-concurrency",
                Title = "Concurrent GetAllRoles burst amplifier",
                Summary =
                    $"Max concurrency {context.Concurrency.MaxOverallConcurrent} during window — overlapping GetAllRoles calls amplify CPU.",
                Confidence = Confidence.Amplifier,
                PlaybookId = Id,
                DisproofCriteria = "Disprove if concurrency is 1 at the metric peak.",
                EvidenceRefs = ["concurrency"]
            });
        }

        return findings;
    }
}

public sealed class GenericHeavyApiPlaybook : IPlaybook
{
    public string Id => "PB-Generic-HeavyApi";

    public IReadOnlyList<Finding> Evaluate(AnalysisDataset dataset, AnalysisContext context)
    {
        // Skip if a specialized playbook already claimed a primary confirmed finding.
        if (context.TopApis.Count == 0)
        {
            return Array.Empty<Finding>();
        }

        var primary = context.TopApis.FirstOrDefault(a =>
            a.Classification is ApiClassification.PrimarySuspect or ApiClassification.Normal);

        if (primary is null || primary.ShareOfTotalDurationPct < 50)
        {
            return Array.Empty<Finding>();
        }

        if (primary.Name.Contains("GetAllRoles", StringComparison.OrdinalIgnoreCase) ||
            primary.Name.Contains("update/sequence", StringComparison.OrdinalIgnoreCase) ||
            primary.SampleUrl.Contains("update/sequence", StringComparison.OrdinalIgnoreCase))
        {
            return Array.Empty<Finding>();
        }

        var highUnexplained = primary.AvgUnexplainedPct > 80;
        var cpuNear = context.Metrics.Any(m =>
            m.Name.Contains("Cpu", StringComparison.OrdinalIgnoreCase) &&
            m.PeakAtUtc.HasValue &&
            dataset.Requests.Any(r =>
                ApiRankingAnalyzer.NormalizeApiKey(r).Equals(primary.Name, StringComparison.OrdinalIgnoreCase) &&
                Math.Abs((r.TimestampUtc - m.PeakAtUtc.Value).TotalMinutes) <= 2));

        if (!highUnexplained && !cpuNear)
        {
            return Array.Empty<Finding>();
        }

        return
        [
            new Finding
            {
                Id = $"{Id}-primary",
                Title = $"Heavy API candidate: {primary.Name}",
                Summary =
                    $"{primary.Name} owns {primary.ShareOfTotalDurationPct:0.0}% of eligible duration " +
                    $"(unexplained≈{primary.AvgUnexplainedPct:0.0}%). " +
                    (cpuNear ? "Burst aligns within ±2 minutes of CPU peak." : "CPU peak alignment not confirmed."),
                Confidence = highUnexplained && cpuNear ? Confidence.StronglySupported : Confidence.NotProven,
                PlaybookId = Id,
                DisproofCriteria = "Disprove if classified as long-lived/cheap-high-volume or if metrics peak elsewhere.",
                EvidenceRefs = ["top-apis", "metrics", "gap-analysis"]
            }
        ];
    }
}
