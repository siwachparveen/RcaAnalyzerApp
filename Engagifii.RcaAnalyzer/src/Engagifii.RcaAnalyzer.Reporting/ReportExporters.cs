using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engagifii.RcaAnalyzer.Domain;

namespace Engagifii.RcaAnalyzer.Reporting;

public interface IReportExporter
{
    string Format { get; }
    Task ExportAsync(RcaReport report, string path, CancellationToken cancellationToken = default);
    string Render(RcaReport report);
}

public sealed class JsonReportExporter : IReportExporter
{
    public string Format => "json";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public string Render(RcaReport report) => JsonSerializer.Serialize(report, Options);

    public async Task ExportAsync(RcaReport report, string path, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        await File.WriteAllTextAsync(path, Render(report), Encoding.UTF8, cancellationToken).ConfigureAwait(false);
    }
}

public sealed class MarkdownReportExporter : IReportExporter
{
    public string Format => "md";

    public async Task ExportAsync(RcaReport report, string path, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        await File.WriteAllTextAsync(path, Render(report), Encoding.UTF8, cancellationToken).ConfigureAwait(false);
    }

    public string Render(RcaReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# CPU/Memory Spike RCA Report");
        sb.AppendLine();
        sb.AppendLine($"Generated: `{report.GeneratedAtUtc}`");
        sb.AppendLine();

        sb.AppendLine("## 1. Executive Summary");
        sb.AppendLine();
        sb.AppendLine(report.ExecutiveSummary);
        sb.AppendLine();

        sb.AppendLine("## 2. Scope");
        sb.AppendLine();
        foreach (var note in report.ScopeNotes)
        {
            sb.AppendLine($"- {note}");
        }

        sb.AppendLine();

        sb.AppendLine("## 3. Incident Timeline");
        sb.AppendLine();
        if (report.Timeline.Count == 0)
        {
            sb.AppendLine("_No timeline events._");
        }
        else
        {
            sb.AppendLine("| UTC / IST | Category | Event | Detail |");
            sb.AppendLine("|---|---|---|---|");
            foreach (var e in report.Timeline)
            {
                sb.AppendLine($"| {TimeZoneUtil.FormatDual(e.TimestampUtc)} | {e.Category} | {Escape(e.Title)} | {Escape(e.Detail)} |");
            }
        }

        sb.AppendLine();
        sb.AppendLine("## 4. Metrics");
        sb.AppendLine();
        sb.AppendLine("| Metric | Peak | At | Aggregation | Incomplete |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var m in report.Metrics)
        {
            sb.AppendLine($"| {m.Name} | {m.PeakValue:0.##} | {(m.PeakAtUtc is null ? "-" : TimeZoneUtil.FormatDual(m.PeakAtUtc.Value))} | {m.Aggregation} | {m.Incomplete} |");
        }

        sb.AppendLine();
        sb.AppendLine("## 5. Top APIs");
        sb.AppendLine();
        sb.AppendLine("| API | Count | Total ms | Max | P95 | Fail | Share% | Class | Unexpl% |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---|---:|");
        foreach (var a in report.TopApis)
        {
            sb.AppendLine($"| {Escape(a.Name)} | {a.Count} | {a.TotalDurationMs:0} | {a.MaxDurationMs:0} | {a.P95DurationMs:0} | {a.FailCount} | {a.ShareOfTotalDurationPct:0.0} | {a.Classification} | {a.AvgUnexplainedPct:0.0} |");
        }

        sb.AppendLine();
        sb.AppendLine("## 6. Tenant Activity");
        sb.AppendLine();
        if (!report.TenantAttributionAvailable)
        {
            sb.AppendLine(
                "**NOT AVAILABLE on primary trigger API** — TenantId/TenantCode not present on the hot-path requests used for RCA attribution.");
            if (report.Tenants.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("_Other APIs in the window did expose tenant fields (informational only):_");
                sb.AppendLine();
                sb.AppendLine("| Tenant | Source | Count | Total ms | Top API |");
                sb.AppendLine("|---|---|---:|---:|---|");
                foreach (var t in report.Tenants)
                {
                    sb.AppendLine($"| {Escape(t.TenantKey)} | {t.Source} | {t.RequestCount} | {t.TotalDurationMs:0} | {Escape(t.TopApi)} |");
                }
            }
        }
        else
        {
            sb.AppendLine("| Tenant | Source | Count | Total ms | Top API |");
            sb.AppendLine("|---|---|---:|---:|---|");
            foreach (var t in report.Tenants)
            {
                sb.AppendLine($"| {Escape(t.TenantKey)} | {t.Source} | {t.RequestCount} | {t.TotalDurationMs:0} | {Escape(t.TopApi)} |");
            }
        }

        sb.AppendLine();
        sb.AppendLine("## 7. Concurrency");
        sb.AppendLine();
        if (report.Concurrency is null)
        {
            sb.AppendLine("_n/a_");
        }
        else
        {
            sb.AppendLine($"- Max overall concurrent: **{report.Concurrency.MaxOverallConcurrent}** at {(report.Concurrency.MaxOverallAtUtc is null ? "-" : TimeZoneUtil.FormatDual(report.Concurrency.MaxOverallAtUtc.Value))}");
            sb.AppendLine();
            sb.AppendLine("| API | Max concurrent | At |");
            sb.AppendLine("|---|---:|---|");
            foreach (var c in report.Concurrency.PerApi)
            {
                sb.AppendLine($"| {Escape(c.ApiName)} | {c.MaxConcurrent} | {(c.AtUtc is null ? "-" : TimeZoneUtil.FormatDual(c.AtUtc.Value))} |");
            }
        }

        sb.AppendLine();
        sb.AppendLine("## 8. SQL / Dependency Findings");
        sb.AppendLine();
        if (report.SqlFindings.Count == 0)
        {
            sb.AppendLine("_No SQL fingerprints matched._");
        }
        else
        {
            foreach (var s in report.SqlFindings)
            {
                sb.AppendLine($"- **{s.Fingerprint}** ({s.Confidence}): {s.Summary} (n={s.SampleCount})");
                if (!string.IsNullOrWhiteSpace(s.SampleData))
                {
                    sb.AppendLine($"  - Sample: `{Escape(s.SampleData)}`");
                }
            }
        }

        sb.AppendLine();
        sb.AppendLine("## 9. Gap Analysis");
        sb.AppendLine();
        sb.AppendLine("| Operation | Request | Req ms | Dep ms | Unexplained ms | Unexpl% |");
        sb.AppendLine("|---|---|---:|---:|---:|---:|");
        foreach (var g in report.GapSamples.Take(15))
        {
            sb.AppendLine($"| `{g.OperationId}` | {Escape(g.RequestName)} | {g.RequestDurationMs:0} | {g.DependencyDurationMs:0} | {g.UnexplainedMs:0} | {g.UnexplainedPct:0.0} |");
        }

        sb.AppendLine();
        sb.AppendLine("## 10. Exceptions / Recycles / Auto-Heal");
        sb.AppendLine();
        if (report.Exceptions.Count == 0)
        {
            sb.AppendLine("_No exceptions in window._");
        }
        else
        {
            foreach (var e in report.Exceptions.Take(20))
            {
                sb.AppendLine($"- {TimeZoneUtil.FormatDual(e.TimestampUtc)} — `{e.Type}`: {Escape(e.Message)}");
            }
        }

        sb.AppendLine();
        sb.AppendLine("## 11. Competing Candidates");
        sb.AppendLine();
        if (report.CompetingCandidates.Count == 0)
        {
            sb.AppendLine("_None classified as long-lived or cheap high-volume._");
        }
        else
        {
            foreach (var c in report.CompetingCandidates)
            {
                sb.AppendLine($"- {Escape(c.Name)} ({c.Classification}) count={c.Count}, totalMs={c.TotalDurationMs:0}");
            }
        }

        sb.AppendLine();
        sb.AppendLine("## 12. Root Cause Classification");
        sb.AppendLine();
        foreach (var f in report.Findings)
        {
            sb.AppendLine($"### [{f.Confidence}] {f.Title}");
            sb.AppendLine();
            sb.AppendLine(f.Summary);
            sb.AppendLine();
            if (!string.IsNullOrWhiteSpace(f.DisproofCriteria))
            {
                sb.AppendLine($"- Disproof: {f.DisproofCriteria}");
            }

            if (!string.IsNullOrWhiteSpace(f.PlaybookId))
            {
                sb.AppendLine($"- Playbook: `{f.PlaybookId}`");
            }

            sb.AppendLine();
        }

        sb.AppendLine("## 13. Final RCA Conclusion");
        sb.AppendLine();
        sb.AppendLine(report.FinalConclusion);
        sb.AppendLine();

        sb.AppendLine("## 14. Recommended Fix / Next Steps");
        sb.AppendLine();
        foreach (var a in report.RecommendedActions)
        {
            sb.AppendLine($"- {a}");
        }

        sb.AppendLine();
        sb.AppendLine("## 15. Evidence catalog");
        sb.AppendLine();
        foreach (var e in report.Evidence)
        {
            sb.AppendLine($"- `{e.Id}` ({e.Kind}): {e.Description}");
        }

        if (report.Warnings.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Warnings");
            sb.AppendLine();
            foreach (var w in report.Warnings)
            {
                sb.AppendLine($"- {w}");
            }
        }

        sb.AppendLine();
        return sb.ToString();
    }

    private static string Escape(string? value) =>
        (value ?? string.Empty).Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
}

public static class ReportExporterFactory
{
    public static IReportExporter ForPath(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".json" => new JsonReportExporter(),
            ".html" or ".htm" => new HtmlReportExporter(),
            ".md" or ".markdown" => new MarkdownReportExporter(),
            _ => new MarkdownReportExporter()
        };
    }
}
