namespace Engagifii.RcaAnalyzer.Domain;

public sealed class MetricPoint
{
    public required DateTimeOffset TimestampUtc { get; init; }
    public double? Average { get; init; }
    public double? Maximum { get; init; }
    public double? Total { get; init; }
    public double? Count { get; init; }
}

public sealed class MetricSeries
{
    public required string Name { get; init; }
    public required string ResourceId { get; init; }
    public string? Unit { get; init; }
    public IReadOnlyList<MetricPoint> Points { get; init; } = Array.Empty<MetricPoint>();

    public MetricPoint? PeakByMaximum() =>
        Points.Where(p => p.Maximum.HasValue).MaxBy(p => p.Maximum);

    public MetricPoint? PeakByAverage() =>
        Points.Where(p => p.Average.HasValue).MaxBy(p => p.Average);
}

public sealed class AiRequestRow
{
    public required string Id { get; init; }
    public required DateTimeOffset TimestampUtc { get; init; }
    public required string Name { get; init; }
    public required string Url { get; init; }
    public required double DurationMs { get; init; }
    public string? ResultCode { get; init; }
    public bool Success { get; init; } = true;
    public string? OperationId { get; init; }
    public string? RoleInstance { get; init; }
    public string? TenantId { get; init; }
    public string? TenantCode { get; init; }
    public ApiClassification Classification { get; set; } = ApiClassification.Normal;
}

public sealed class AiDependencyRow
{
    public required string Id { get; init; }
    public required DateTimeOffset TimestampUtc { get; init; }
    public required string Type { get; init; }
    public required string Name { get; init; }
    public string? Target { get; init; }
    public string? Data { get; init; }
    public required double DurationMs { get; init; }
    public bool Success { get; init; } = true;
    public string? OperationId { get; init; }
    public string? ResultCode { get; init; }
}

public sealed class AiExceptionRow
{
    public required DateTimeOffset TimestampUtc { get; init; }
    public required string Type { get; init; }
    public string? Message { get; init; }
    public string? OperationId { get; init; }
    public string? ProblemId { get; init; }
    public double? OuterMessageCount { get; init; }
}

public sealed class ResolvedTarget
{
    public required TargetKind RequestedKind { get; init; }
    public required string SubscriptionId { get; init; }
    public required string ResourceGroup { get; init; }
    public string? PlanResourceId { get; init; }
    public string? PlanName { get; init; }
    public IReadOnlyList<string> WebAppNames { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> WebAppResourceIds { get; init; } = Array.Empty<string>();
    public string? PrimaryWebAppName { get; init; }
    public string? PrimaryWebAppResourceId { get; init; }
    public string? AppInsightsResourceId { get; init; }
    public string? AppInsightsName { get; init; }
    public string? AppInsightsAppId { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}

public sealed class AnalysisDataset
{
    public required AnalysisRequest Request { get; init; }
    public required ResolvedTarget Target { get; init; }
    public IReadOnlyList<MetricSeries> Metrics { get; init; } = Array.Empty<MetricSeries>();
    public IReadOnlyList<AiRequestRow> Requests { get; init; } = Array.Empty<AiRequestRow>();
    public IReadOnlyList<AiDependencyRow> Dependencies { get; init; } = Array.Empty<AiDependencyRow>();
    public IReadOnlyList<AiExceptionRow> Exceptions { get; init; } = Array.Empty<AiExceptionRow>();
    public IReadOnlyList<EvidenceItem> Evidence { get; init; } = Array.Empty<EvidenceItem>();
}
