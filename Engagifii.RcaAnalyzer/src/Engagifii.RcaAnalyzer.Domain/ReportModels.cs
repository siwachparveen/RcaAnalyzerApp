namespace Engagifii.RcaAnalyzer.Domain;

public sealed class Finding
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Summary { get; init; }
    public required Confidence Confidence { get; init; }
    public string? PlaybookId { get; init; }
    public string? DisproofCriteria { get; init; }
    public IReadOnlyList<string> EvidenceRefs { get; init; } = Array.Empty<string>();
}

public sealed class TimelineEvent
{
    public required DateTimeOffset TimestampUtc { get; init; }
    public required string Title { get; init; }
    public string? Detail { get; init; }
    public string? Category { get; init; }
}

public sealed class ApiRankingRow
{
    public required string Name { get; init; }
    public required string SampleUrl { get; init; }
    public int Count { get; init; }
    public double TotalDurationMs { get; init; }
    public double MaxDurationMs { get; init; }
    public double P95DurationMs { get; init; }
    public int FailCount { get; init; }
    public double ShareOfTotalDurationPct { get; set; }
    public ApiClassification Classification { get; set; }
    public double AvgUnexplainedMs { get; set; }
    public double AvgUnexplainedPct { get; set; }
}

public sealed class TenantActivityRow
{
    public required string TenantKey { get; init; }
    public required string Source { get; init; }
    public int RequestCount { get; init; }
    public double TotalDurationMs { get; init; }
    public string? TopApi { get; init; }
}

public sealed class ConcurrencySummary
{
    public int MaxOverallConcurrent { get; init; }
    public DateTimeOffset? MaxOverallAtUtc { get; init; }
    public IReadOnlyList<ApiConcurrencyRow> PerApi { get; init; } = Array.Empty<ApiConcurrencyRow>();
}

public sealed class ApiConcurrencyRow
{
    public required string ApiName { get; init; }
    public int MaxConcurrent { get; init; }
    public DateTimeOffset? AtUtc { get; init; }
}

public sealed class SqlFinding
{
    public required string Fingerprint { get; init; }
    public required string Summary { get; init; }
    public int SampleCount { get; init; }
    public string? SampleData { get; init; }
    public Confidence Confidence { get; init; }
}

public sealed class GapAnalysisRow
{
    public required string OperationId { get; init; }
    public required string RequestName { get; init; }
    public double RequestDurationMs { get; init; }
    public double DependencyDurationMs { get; init; }
    public double UnexplainedMs { get; init; }
    public double UnexplainedPct { get; init; }
}

public sealed class EvidenceItem
{
    public required string Id { get; init; }
    public required string Kind { get; init; }
    public required string Description { get; init; }
    public string? QueryOrPath { get; init; }
}

public sealed class MetricSnapshot
{
    public required string Name { get; init; }
    public double? PeakValue { get; init; }
    public DateTimeOffset? PeakAtUtc { get; init; }
    public string? Aggregation { get; init; }
    public bool Incomplete { get; init; }
}

public sealed class RcaReport
{
    public required string GeneratedAtUtc { get; init; }
    public required AnalysisRequest Request { get; init; }
    public required ResolvedTarget Target { get; init; }
    public required string ExecutiveSummary { get; init; }
    public required string FinalConclusion { get; init; }
    public IReadOnlyList<string> ScopeNotes { get; init; } = Array.Empty<string>();
    public IReadOnlyList<TimelineEvent> Timeline { get; init; } = Array.Empty<TimelineEvent>();
    public IReadOnlyList<MetricSnapshot> Metrics { get; init; } = Array.Empty<MetricSnapshot>();
    public IReadOnlyList<ApiRankingRow> TopApis { get; init; } = Array.Empty<ApiRankingRow>();
    public IReadOnlyList<TenantActivityRow> Tenants { get; init; } = Array.Empty<TenantActivityRow>();
    public bool TenantAttributionAvailable { get; init; }
    public ConcurrencySummary? Concurrency { get; init; }
    public IReadOnlyList<SqlFinding> SqlFindings { get; init; } = Array.Empty<SqlFinding>();
    public IReadOnlyList<GapAnalysisRow> GapSamples { get; init; } = Array.Empty<GapAnalysisRow>();
    public IReadOnlyList<AiExceptionRow> Exceptions { get; init; } = Array.Empty<AiExceptionRow>();
    public IReadOnlyList<ApiRankingRow> CompetingCandidates { get; init; } = Array.Empty<ApiRankingRow>();
    public IReadOnlyList<Finding> Findings { get; init; } = Array.Empty<Finding>();
    public IReadOnlyList<string> RecommendedActions { get; init; } = Array.Empty<string>();
    public IReadOnlyList<EvidenceItem> Evidence { get; init; } = Array.Empty<EvidenceItem>();
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}
