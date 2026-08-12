using Engagifii.RcaAnalyzer.Domain;

namespace Engagifii.RcaAnalyzer.Application.Analyzers;

public static class RequestClassifier
{
    public static ApiClassification Classify(AiRequestRow request)
    {
        var url = request.Url ?? string.Empty;
        var name = request.Name ?? string.Empty;

        if (url.Contains("/notify", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("/notify", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(request.ResultCode, "101", StringComparison.OrdinalIgnoreCase))
        {
            return ApiClassification.LongLivedConnection;
        }

        return ApiClassification.Normal;
    }

    public static void ApplyClassifications(IEnumerable<AiRequestRow> requests)
    {
        foreach (var r in requests)
        {
            r.Classification = Classify(r);
        }
    }
}

public static class ApiRankingAnalyzer
{
    public static IReadOnlyList<ApiRankingRow> Rank(
        IReadOnlyList<AiRequestRow> requests,
        IReadOnlyDictionary<string, GapStats>? gapsByOperation = null,
        int topN = 25)
    {
        RequestClassifier.ApplyClassifications(requests);

        var ranked = requests
            .GroupBy(r => NormalizeApiKey(r))
            .Select(g =>
            {
                var durations = g.Select(x => x.DurationMs).OrderBy(x => x).ToArray();
                var total = durations.Sum();
                var gaps = g
                    .Where(x => x.OperationId is not null && gapsByOperation is not null && gapsByOperation.ContainsKey(x.OperationId))
                    .Select(x => gapsByOperation![x.OperationId!])
                    .ToList();

                return new ApiRankingRow
                {
                    Name = g.Key,
                    SampleUrl = g.Select(x => x.Url).FirstOrDefault(u => !string.IsNullOrWhiteSpace(u)) ?? g.Key,
                    Count = g.Count(),
                    TotalDurationMs = total,
                    MaxDurationMs = durations.Length == 0 ? 0 : durations.Max(),
                    P95DurationMs = Percentile(durations, 0.95),
                    FailCount = g.Count(x => !x.Success || IsFailureCode(x.ResultCode)),
                    Classification = g.Any(x => x.Classification == ApiClassification.LongLivedConnection)
                        ? ApiClassification.LongLivedConnection
                        : ApiClassification.Normal,
                    AvgUnexplainedMs = gaps.Count == 0 ? 0 : gaps.Average(x => x.UnexplainedMs),
                    AvgUnexplainedPct = gaps.Count == 0 ? 0 : gaps.Average(x => x.UnexplainedPct)
                };
            })
            .OrderByDescending(x => x.TotalDurationMs)
            .ToList();

        var eligibleTotal = ranked
            .Where(x => x.Classification != ApiClassification.LongLivedConnection)
            .Sum(x => x.TotalDurationMs);

        foreach (var row in ranked)
        {
            row.ShareOfTotalDurationPct = eligibleTotal <= 0 || row.Classification == ApiClassification.LongLivedConnection
                ? 0
                : 100.0 * row.TotalDurationMs / eligibleTotal;

            if (row.Classification == ApiClassification.LongLivedConnection)
            {
                continue;
            }

            if (row.Count >= 20 && row.MaxDurationMs < 200 && row.ShareOfTotalDurationPct < 5)
            {
                row.Classification = ApiClassification.CheapHighVolume;
            }
        }

        PromotePrimarySuspect(ranked);
        return ranked.Take(topN).ToList();
    }

    /// <summary>
    /// Prefer CPU-like drivers: weight total duration by unexplained % so a slightly smaller
    /// but heavily in-process API beats a larger mostly-IO paging API.
    /// </summary>
    public static void PromotePrimarySuspect(IList<ApiRankingRow> ranked)
    {
        foreach (var row in ranked.Where(r => r.Classification == ApiClassification.PrimarySuspect))
        {
            row.Classification = ApiClassification.Normal;
        }

        var primary = ranked
            .Where(r => r.Classification == ApiClassification.Normal)
            .OrderByDescending(CpuDriverScore)
            .ThenByDescending(r => r.AvgUnexplainedPct)
            .ThenByDescending(r => r.TotalDurationMs)
            .FirstOrDefault();

        if (primary is not null)
        {
            primary.Classification = ApiClassification.PrimarySuspect;
        }
    }

    public static void PromotePrimarySuspectByName(IList<ApiRankingRow> ranked, string? apiNameContains)
    {
        if (string.IsNullOrWhiteSpace(apiNameContains))
        {
            PromotePrimarySuspect(ranked);
            return;
        }

        foreach (var row in ranked.Where(r => r.Classification == ApiClassification.PrimarySuspect))
        {
            row.Classification = ApiClassification.Normal;
        }

        var match = ranked.FirstOrDefault(r =>
            r.Classification != ApiClassification.LongLivedConnection &&
            (r.Name.Contains(apiNameContains, StringComparison.OrdinalIgnoreCase) ||
             r.SampleUrl.Contains(apiNameContains, StringComparison.OrdinalIgnoreCase)));

        if (match is not null)
        {
            if (match.Classification == ApiClassification.CheapHighVolume)
            {
                match.Classification = ApiClassification.Normal;
            }

            match.Classification = ApiClassification.PrimarySuspect;
            return;
        }

        PromotePrimarySuspect(ranked);
    }

    public static double CpuDriverScore(ApiRankingRow row)
    {
        var unexplained = Math.Clamp(row.AvgUnexplainedPct / 100.0, 0, 1);
        var patternBonus = IsKnownSpikePattern(row.Name, row.SampleUrl) ? 1.35 : 1.0;
        // 20% raw duration + 80% unexplained-weighted duration, with pattern boost.
        return row.TotalDurationMs * (0.2 + 0.8 * unexplained) * patternBonus;
    }

    public static bool IsKnownSpikePattern(string? name, string? url = null)
    {
        var text = $"{name} {url}";
        return text.Contains("UpdateOrderSequence", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("tenantposition/update/sequence", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("GetAllRoles", StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<ApiRankingRow> CompetingCandidates(IReadOnlyList<ApiRankingRow> ranked) =>
        ranked
            .Where(r => r.Classification is ApiClassification.LongLivedConnection or ApiClassification.CheapHighVolume)
            .Take(10)
            .ToList();

    public static string NormalizeApiKey(AiRequestRow r)
    {
        if (!string.IsNullOrWhiteSpace(r.Name) &&
            !r.Name.StartsWith("GET ", StringComparison.OrdinalIgnoreCase) &&
            !r.Name.StartsWith("POST ", StringComparison.OrdinalIgnoreCase))
        {
            // Prefer operation name when it looks like a route/action.
            if (r.Name.Contains('/') || r.Name.Contains("Get", StringComparison.OrdinalIgnoreCase) ||
                r.Name.Contains("Update", StringComparison.OrdinalIgnoreCase))
            {
                return r.Name.Trim();
            }
        }

        if (!string.IsNullOrWhiteSpace(r.Name))
        {
            return r.Name.Trim();
        }

        return StripQuery(r.Url);
    }

    private static string StripQuery(string url)
    {
        var q = url.IndexOf('?', StringComparison.Ordinal);
        return q >= 0 ? url[..q] : url;
    }

    private static bool IsFailureCode(string? code) =>
        code is not null &&
        int.TryParse(code, out var n) &&
        n >= 400;

    private static double Percentile(IReadOnlyList<double> sortedAscending, double p)
    {
        if (sortedAscending.Count == 0) return 0;
        if (sortedAscending.Count == 1) return sortedAscending[0];
        var idx = (int)Math.Ceiling(p * sortedAscending.Count) - 1;
        idx = Math.Clamp(idx, 0, sortedAscending.Count - 1);
        return sortedAscending[idx];
    }
}

public sealed class GapStats
{
    public double UnexplainedMs { get; init; }
    public double UnexplainedPct { get; init; }
    public double DependencyDurationMs { get; init; }
}

public static class GapAnalyzer
{
    public static (IReadOnlyList<GapAnalysisRow> Samples, IReadOnlyDictionary<string, GapStats> ByOperation) Analyze(
        IReadOnlyList<AiRequestRow> requests,
        IReadOnlyList<AiDependencyRow> dependencies,
        int sampleSize = 20)
    {
        RequestClassifier.ApplyClassifications(requests);

        var depsByOp = dependencies
            .Where(d => !string.IsNullOrWhiteSpace(d.OperationId))
            .GroupBy(d => d.OperationId!)
            .ToDictionary(g => g.Key, g => g.ToList());

        var rows = new List<GapAnalysisRow>();
        var byOp = new Dictionary<string, GapStats>(StringComparer.OrdinalIgnoreCase);

        foreach (var req in requests.Where(r => !string.IsNullOrWhiteSpace(r.OperationId)))
        {
            depsByOp.TryGetValue(req.OperationId!, out var deps);
            var depSum = deps?.Sum(d => d.DurationMs) ?? 0;
            var unexplained = Math.Max(0, req.DurationMs - depSum);
            var pct = req.DurationMs <= 0 ? 0 : 100.0 * unexplained / req.DurationMs;

            var stats = new GapStats
            {
                UnexplainedMs = unexplained,
                UnexplainedPct = pct,
                DependencyDurationMs = depSum
            };
            byOp[req.OperationId!] = stats;

            rows.Add(new GapAnalysisRow
            {
                OperationId = req.OperationId!,
                RequestName = ApiRankingAnalyzer.NormalizeApiKey(req),
                RequestDurationMs = req.DurationMs,
                DependencyDurationMs = depSum,
                UnexplainedMs = unexplained,
                UnexplainedPct = pct
            });
        }

        // Exclude long-lived connections from gap samples — they dominate unexplained ms without being CPU drivers.
        var longLivedOps = requests
            .Where(r => r.Classification == ApiClassification.LongLivedConnection && r.OperationId is not null)
            .Select(r => r.OperationId!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var samples = rows
            .Where(r => !longLivedOps.Contains(r.OperationId))
            .OrderByDescending(r => r.UnexplainedMs)
            .Take(sampleSize)
            .ToList();

        return (samples, byOp);
    }
}

public static class ConcurrencyAnalyzer
{
    public static ConcurrencySummary Analyze(IReadOnlyList<AiRequestRow> requests)
    {
        var overall = MaxConcurrent(requests, out var overallAt);
        var perApi = requests
            .GroupBy(ApiRankingAnalyzer.NormalizeApiKey)
            .Select(g =>
            {
                var max = MaxConcurrent(g.ToList(), out var at);
                return new ApiConcurrencyRow
                {
                    ApiName = g.Key,
                    MaxConcurrent = max,
                    AtUtc = at
                };
            })
            .OrderByDescending(x => x.MaxConcurrent)
            .Take(15)
            .ToList();

        return new ConcurrencySummary
        {
            MaxOverallConcurrent = overall,
            MaxOverallAtUtc = overallAt,
            PerApi = perApi
        };
    }

    private static int MaxConcurrent(IReadOnlyList<AiRequestRow> requests, out DateTimeOffset? at)
    {
        at = null;
        if (requests.Count == 0) return 0;

        var events = new List<(DateTimeOffset Ts, int Delta)>();
        foreach (var r in requests)
        {
            var start = r.TimestampUtc;
            var end = r.TimestampUtc.AddMilliseconds(Math.Max(1, r.DurationMs));
            events.Add((start, 1));
            events.Add((end, -1));
        }

        events.Sort((a, b) =>
        {
            var cmp = a.Ts.CompareTo(b.Ts);
            return cmp != 0 ? cmp : a.Delta.CompareTo(b.Delta); // ends before starts at same ts
        });

        var cur = 0;
        var max = 0;
        foreach (var e in events)
        {
            cur += e.Delta;
            if (cur > max)
            {
                max = cur;
                at = e.Ts;
            }
        }

        return max;
    }
}

public static class TenantAnalyzer
{
    public static (IReadOnlyList<TenantActivityRow> Rows, bool Available) Analyze(IReadOnlyList<AiRequestRow> requests)
    {
        var keyed = ExtractKeyed(requests);
        if (keyed.Count == 0)
        {
            return (Array.Empty<TenantActivityRow>(), false);
        }

        var rows = keyed
            .GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new TenantActivityRow
            {
                TenantKey = g.Key,
                Source = g.Select(x => x.Source).First(),
                RequestCount = g.Count(),
                TotalDurationMs = g.Sum(x => x.Req.DurationMs),
                TopApi = g.GroupBy(x => ApiRankingAnalyzer.NormalizeApiKey(x.Req))
                    .OrderByDescending(x => x.Sum(i => i.Req.DurationMs))
                    .Select(x => x.Key)
                    .FirstOrDefault()
            })
            .OrderByDescending(x => x.TotalDurationMs)
            .Take(20)
            .ToList();

        return (rows, true);
    }

    /// <summary>
    /// Tenant attribution for RCA conclusions must be judged on the trigger API, not the whole window.
    /// </summary>
    public static bool HasAttribution(IEnumerable<AiRequestRow> requests) =>
        ExtractKeyed(requests).Count > 0;

    public static IReadOnlyList<AiRequestRow> SelectTriggerRequests(
        IReadOnlyList<AiRequestRow> requests,
        IReadOnlyList<ApiRankingRow> topApis)
    {
        var known = requests
            .Where(r => ApiRankingAnalyzer.IsKnownSpikePattern(r.Name, r.Url))
            .ToList();
        if (known.Count > 0)
        {
            return known;
        }

        var primary = topApis.FirstOrDefault(a => a.Classification == ApiClassification.PrimarySuspect)
                      ?? topApis.FirstOrDefault(a => a.Classification == ApiClassification.Normal);
        if (primary is null)
        {
            return Array.Empty<AiRequestRow>();
        }

        return requests
            .Where(r => ApiRankingAnalyzer.NormalizeApiKey(r)
                .Equals(primary.Name, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private static List<(string Key, string Source, AiRequestRow Req)> ExtractKeyed(IEnumerable<AiRequestRow> requests)
    {
        var keyed = new List<(string Key, string Source, AiRequestRow Req)>();

        foreach (var r in requests)
        {
            if (!string.IsNullOrWhiteSpace(r.TenantId))
            {
                keyed.Add((r.TenantId!, "customDimensions.TenantId", r));
                continue;
            }

            if (!string.IsNullOrWhiteSpace(r.TenantCode))
            {
                keyed.Add((r.TenantCode!, "customDimensions.TenantCode", r));
                continue;
            }

            var fromUrl = ExtractQueryValue(r.Url, "tenantCode") ?? ExtractQueryValue(r.Url, "tenantId");
            if (!string.IsNullOrWhiteSpace(fromUrl))
            {
                keyed.Add((fromUrl!, "url.query", r));
            }
        }

        return keyed;
    }

    private static string? ExtractQueryValue(string url, string key)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var qIndex = url.IndexOf('?', StringComparison.Ordinal);
        if (qIndex < 0) return null;
        var query = url[(qIndex + 1)..];
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2 && kv[0].Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                return Uri.UnescapeDataString(kv[1]);
            }
        }

        return null;
    }
}

public static class SqlFingerprintAnalyzer
{
    public static IReadOnlyList<SqlFinding> Analyze(IReadOnlyList<AiDependencyRow> dependencies)
    {
        var sql = dependencies
            .Where(d => d.Type.Contains("SQL", StringComparison.OrdinalIgnoreCase) ||
                        d.Type.Contains("Database", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var findings = new List<SqlFinding>();

        var fullTable = sql.Where(d =>
            (d.Data?.Contains("[TenantPositionMaster]", StringComparison.OrdinalIgnoreCase) ?? false) &&
            !HasWhereClause(d.Data)).ToList();

        if (fullTable.Count > 0)
        {
            findings.Add(new SqlFinding
            {
                Fingerprint = "TenantPositionMaster-full-scan",
                Summary = "SQL against [TenantPositionMaster] without WHERE — consistent with client-side Find(Func) full-table load.",
                SampleCount = fullTable.Count,
                SampleData = Truncate(fullTable[0].Data),
                Confidence = Confidence.Confirmed
            });
        }

        var deepInclude = sql.Where(d =>
            LooksLikeMultiInclude(d.Data) ||
            (d.Name?.Contains("GetAllRoles", StringComparison.OrdinalIgnoreCase) ?? false)).ToList();

        if (deepInclude.Count >= 3)
        {
            findings.Add(new SqlFinding
            {
                Fingerprint = "deep-include-multi-statement",
                Summary = "Multiple related SQL statements per operation — consistent with deep EF Include graphs (e.g. GetAllRoles).",
                SampleCount = deepInclude.Count,
                SampleData = Truncate(deepInclude[0].Data),
                Confidence = Confidence.StronglySupported
            });
        }

        return findings;
    }

    private static bool HasWhereClause(string? sql) =>
        sql is not null && sql.Contains("WHERE", StringComparison.OrdinalIgnoreCase);

    private static bool LooksLikeMultiInclude(string? sql)
    {
        if (string.IsNullOrWhiteSpace(sql)) return false;
        var joinCount = CountOccurrences(sql, "JOIN");
        return joinCount >= 3 || sql.Contains("Permission", StringComparison.OrdinalIgnoreCase);
    }

    private static int CountOccurrences(string haystack, string needle)
    {
        var count = 0;
        var idx = 0;
        while ((idx = haystack.IndexOf(needle, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            count++;
            idx += needle.Length;
        }

        return count;
    }

    private static string? Truncate(string? value, int max = 240)
    {
        if (string.IsNullOrEmpty(value)) return value;
        return value.Length <= max ? value : value[..max] + "…";
    }
}

public static class MetricsAnalyzer
{
    public static IReadOnlyList<MetricSnapshot> Summarize(IReadOnlyList<MetricSeries> series)
    {
        return series.Select(s =>
        {
            var peakMax = s.PeakByMaximum();
            var peakAvg = s.PeakByAverage();
            var useMax = peakMax?.Maximum;
            var useAvg = peakAvg?.Average;
            var incomplete = s.Points.Count == 0 || s.Points.All(p => p.Average is null && p.Maximum is null);

            if (useMax is not null)
            {
                return new MetricSnapshot
                {
                    Name = s.Name,
                    PeakValue = useMax,
                    PeakAtUtc = peakMax!.TimestampUtc,
                    Aggregation = "Maximum",
                    Incomplete = incomplete
                };
            }

            return new MetricSnapshot
            {
                Name = s.Name,
                PeakValue = useAvg,
                PeakAtUtc = peakAvg?.TimestampUtc,
                Aggregation = "Average",
                Incomplete = incomplete
            };
        }).ToList();
    }
}

public static class TimelineBuilder
{
    public static IReadOnlyList<TimelineEvent> Build(
        IReadOnlyList<MetricSnapshot> metrics,
        IReadOnlyList<ApiRankingRow> topApis,
        IReadOnlyList<AiRequestRow> requests,
        IReadOnlyList<AiExceptionRow> exceptions)
    {
        var events = new List<TimelineEvent>();

        foreach (var m in metrics.Where(m => m.PeakAtUtc.HasValue && m.PeakValue.HasValue))
        {
            events.Add(new TimelineEvent
            {
                TimestampUtc = m.PeakAtUtc!.Value,
                Title = $"{m.Name} peak",
                Detail = $"{m.PeakValue:0.##} ({m.Aggregation})",
                Category = "metrics"
            });
        }

        var primary = topApis.FirstOrDefault(a => a.Classification == ApiClassification.PrimarySuspect)
                      ?? topApis.FirstOrDefault(a => a.Classification == ApiClassification.Normal);
        if (primary is not null)
        {
            var burst = requests
                .Where(r => ApiRankingAnalyzer.NormalizeApiKey(r).Equals(primary.Name, StringComparison.OrdinalIgnoreCase))
                .OrderBy(r => r.TimestampUtc)
                .FirstOrDefault();
            if (burst is not null)
            {
                events.Add(new TimelineEvent
                {
                    TimestampUtc = burst.TimestampUtc,
                    Title = $"API burst start: {primary.Name}",
                    Detail = $"count={primary.Count}, totalDur={primary.TotalDurationMs:0}ms, share={primary.ShareOfTotalDurationPct:0.0}%",
                    Category = "api"
                });
            }
        }

        foreach (var ex in exceptions.OrderBy(e => e.TimestampUtc).Take(10))
        {
            events.Add(new TimelineEvent
            {
                TimestampUtc = ex.TimestampUtc,
                Title = $"Exception: {ex.Type}",
                Detail = ex.Message,
                Category = "exception"
            });
        }

        return events.OrderBy(e => e.TimestampUtc).ToList();
    }
}
