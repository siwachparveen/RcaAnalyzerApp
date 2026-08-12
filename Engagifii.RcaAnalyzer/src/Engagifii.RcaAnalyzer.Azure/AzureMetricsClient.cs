using Azure.Monitor.Query;
using Azure.Monitor.Query.Models;
using Engagifii.RcaAnalyzer.Application.Abstractions;
using Engagifii.RcaAnalyzer.Domain;
using Microsoft.Extensions.Logging;

namespace Engagifii.RcaAnalyzer.Azure;

public sealed class AzureMetricsClient : IMetricsClient
{
    private readonly AzureCredentialProvider _credentials;
    private readonly ILogger<AzureMetricsClient>? _logger;

    public AzureMetricsClient(AzureCredentialProvider credentials, ILogger<AzureMetricsClient>? logger = null)
    {
        _credentials = credentials;
        _logger = logger;
    }

    public async Task<IReadOnlyList<MetricSeries>> GetMetricsAsync(
        ResolvedTarget target,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CancellationToken cancellationToken = default)
    {
        var client = new MetricsQueryClient(_credentials.Credential);
        var results = new List<MetricSeries>();
        var range = new QueryTimeRange(startUtc, endUtc);

        if (!string.IsNullOrWhiteSpace(target.PlanResourceId))
        {
            results.AddRange(await QueryAsync(
                client,
                target.PlanResourceId,
                ["CpuPercentage", "MemoryPercentage"],
                range,
                cancellationToken).ConfigureAwait(false));
        }

        var appId = target.PrimaryWebAppResourceId;
        if (!string.IsNullOrWhiteSpace(appId))
        {
            results.AddRange(await QueryAsync(
                client,
                appId,
                ["Requests", "Http5xx", "AverageResponseTime", "CpuTime"],
                range,
                cancellationToken).ConfigureAwait(false));
        }

        return results;
    }

    private async Task<IReadOnlyList<MetricSeries>> QueryAsync(
        MetricsQueryClient client,
        string resourceId,
        string[] metricNames,
        QueryTimeRange range,
        CancellationToken ct)
    {
        try
        {
            var response = await client.QueryResourceAsync(
                resourceId,
                metricNames,
                new MetricsQueryOptions
                {
                    TimeRange = range,
                    Granularity = TimeSpan.FromMinutes(1),
                    Aggregations = { MetricAggregationType.Average, MetricAggregationType.Maximum, MetricAggregationType.Total, MetricAggregationType.Count }
                },
                ct).ConfigureAwait(false);

            var list = new List<MetricSeries>();
            foreach (var metric in response.Value.Metrics)
            {
                var points = new List<MetricPoint>();
                foreach (var ts in metric.TimeSeries)
                {
                    foreach (var v in ts.Values)
                    {
                        points.Add(new MetricPoint
                        {
                            TimestampUtc = v.TimeStamp.ToUniversalTime(),
                            Average = v.Average,
                            Maximum = v.Maximum,
                            Total = v.Total,
                            Count = v.Count
                        });
                    }
                }

                list.Add(new MetricSeries
                {
                    Name = metric.Name,
                    ResourceId = resourceId,
                    Unit = metric.Unit.ToString(),
                    Points = points
                });
            }

            return list;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Metrics query failed for {ResourceId}", resourceId);
            return metricNames.Select(n => new MetricSeries
            {
                Name = n,
                ResourceId = resourceId,
                Points = Array.Empty<MetricPoint>()
            }).ToList();
        }
    }
}
