using Engagifii.RcaAnalyzer.Domain;

namespace Engagifii.RcaAnalyzer.Application.Abstractions;

public interface IResourceResolver
{
    Task<ResolvedTarget> ResolveAsync(AnalysisRequest request, CancellationToken cancellationToken = default);
}

public interface IMetricsClient
{
    Task<IReadOnlyList<MetricSeries>> GetMetricsAsync(
        ResolvedTarget target,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CancellationToken cancellationToken = default);
}

public interface IAppInsightsClient
{
    Task<(IReadOnlyList<AiRequestRow> Requests, IReadOnlyList<AiDependencyRow> Dependencies, IReadOnlyList<AiExceptionRow> Exceptions, IReadOnlyList<EvidenceItem> Evidence)>
        QueryWindowAsync(
            ResolvedTarget target,
            AnalysisRequest request,
            CancellationToken cancellationToken = default);
}

public interface IPlaybook
{
    string Id { get; }
    IReadOnlyList<Finding> Evaluate(AnalysisDataset dataset, AnalysisContext context);
}

public sealed class AnalysisContext
{
    public required IReadOnlyList<ApiRankingRow> TopApis { get; init; }
    public required IReadOnlyList<TenantActivityRow> Tenants { get; init; }
    public required bool TenantAttributionAvailable { get; init; }
    public required ConcurrencySummary Concurrency { get; init; }
    public required IReadOnlyList<SqlFinding> SqlFindings { get; init; }
    public required IReadOnlyList<GapAnalysisRow> GapSamples { get; init; }
    public required IReadOnlyList<MetricSnapshot> Metrics { get; init; }
    public required IReadOnlyList<ApiRankingRow> CompetingCandidates { get; init; }
}
