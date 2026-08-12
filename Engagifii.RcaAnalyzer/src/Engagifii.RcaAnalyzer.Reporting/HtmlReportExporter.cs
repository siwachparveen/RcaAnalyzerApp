using System.Net;
using System.Text;
using Engagifii.RcaAnalyzer.Domain;

namespace Engagifii.RcaAnalyzer.Reporting;

public sealed class HtmlReportExporter : IReportExporter
{
    public string Format => "html";

    public async Task ExportAsync(RcaReport report, string path, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        await File.WriteAllTextAsync(path, Render(report), Encoding.UTF8, cancellationToken).ConfigureAwait(false);
    }

    public string Render(RcaReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"en\"><head>");
        sb.AppendLine("<meta charset=\"utf-8\" />");
        sb.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" />");
        sb.AppendLine("<title>CPU/Memory Spike RCA Report</title>");
        sb.AppendLine("<style>");
        sb.AppendLine(Css);
        sb.AppendLine("</style></head><body>");
        sb.AppendLine("<article class=\"report\">");
        sb.AppendLine("<header>");
        sb.AppendLine("<h1>CPU/Memory Spike RCA Report</h1>");
        sb.AppendLine($"<p class=\"meta\">Generated: <code>{H(report.GeneratedAtUtc)}</code></p>");
        sb.AppendLine("</header>");

        Section(sb, "1. Executive Summary", () =>
        {
            sb.AppendLine($"<p>{H(report.ExecutiveSummary)}</p>");
        });

        Section(sb, "2. Scope", () =>
        {
            sb.AppendLine("<ul>");
            foreach (var note in report.ScopeNotes)
            {
                sb.AppendLine($"<li>{H(note)}</li>");
            }

            sb.AppendLine("</ul>");
        });

        Section(sb, "3. Incident Timeline", () =>
        {
            if (report.Timeline.Count == 0)
            {
                sb.AppendLine("<p class=\"muted\">No timeline events.</p>");
                return;
            }

            sb.AppendLine("<table><thead><tr><th>UTC / IST</th><th>Category</th><th>Event</th><th>Detail</th></tr></thead><tbody>");
            foreach (var e in report.Timeline)
            {
                sb.AppendLine(
                    $"<tr><td>{H(TimeZoneUtil.FormatDual(e.TimestampUtc))}</td><td>{H(e.Category)}</td><td>{H(e.Title)}</td><td>{H(e.Detail)}</td></tr>");
            }

            sb.AppendLine("</tbody></table>");
        });

        Section(sb, "4. Metrics", () =>
        {
            sb.AppendLine("<table><thead><tr><th>Metric</th><th>Peak</th><th>At</th><th>Aggregation</th><th>Incomplete</th></tr></thead><tbody>");
            foreach (var m in report.Metrics)
            {
                var at = m.PeakAtUtc is null ? "-" : TimeZoneUtil.FormatDual(m.PeakAtUtc.Value);
                sb.AppendLine(
                    $"<tr><td>{H(m.Name)}</td><td>{m.PeakValue:0.##}</td><td>{H(at)}</td><td>{H(m.Aggregation)}</td><td>{m.Incomplete}</td></tr>");
            }

            sb.AppendLine("</tbody></table>");
        });

        Section(sb, "5. Top APIs", () =>
        {
            sb.AppendLine(
                "<table><thead><tr><th>API</th><th>Count</th><th>Total ms</th><th>Max</th><th>P95</th><th>Fail</th><th>Share%</th><th>Class</th><th>Unexpl%</th></tr></thead><tbody>");
            foreach (var a in report.TopApis)
            {
                sb.AppendLine(
                    $"<tr><td>{H(a.Name)}</td><td class=\"n\">{a.Count}</td><td class=\"n\">{a.TotalDurationMs:0}</td><td class=\"n\">{a.MaxDurationMs:0}</td><td class=\"n\">{a.P95DurationMs:0}</td><td class=\"n\">{a.FailCount}</td><td class=\"n\">{a.ShareOfTotalDurationPct:0.0}</td><td>{H(a.Classification.ToString())}</td><td class=\"n\">{a.AvgUnexplainedPct:0.0}</td></tr>");
            }

            sb.AppendLine("</tbody></table>");
        });

        Section(sb, "6. Tenant Activity", () =>
        {
            if (!report.TenantAttributionAvailable)
            {
                sb.AppendLine(
                    "<p><strong>NOT AVAILABLE on primary trigger API</strong> — TenantId/TenantCode not present on the hot-path requests used for RCA attribution.</p>");
                if (report.Tenants.Count > 0)
                {
                    sb.AppendLine("<p class=\"muted\">Other APIs in the window did expose tenant fields (informational only):</p>");
                    WriteTenantTable(sb, report);
                }
            }
            else
            {
                WriteTenantTable(sb, report);
            }
        });

        Section(sb, "7. Concurrency", () =>
        {
            if (report.Concurrency is null)
            {
                sb.AppendLine("<p class=\"muted\">n/a</p>");
                return;
            }

            var at = report.Concurrency.MaxOverallAtUtc is null
                ? "-"
                : TimeZoneUtil.FormatDual(report.Concurrency.MaxOverallAtUtc.Value);
            sb.AppendLine(
                $"<p>Max overall concurrent: <strong>{report.Concurrency.MaxOverallConcurrent}</strong> at {H(at)}</p>");
            sb.AppendLine("<table><thead><tr><th>API</th><th>Max concurrent</th><th>At</th></tr></thead><tbody>");
            foreach (var c in report.Concurrency.PerApi)
            {
                var cat = c.AtUtc is null ? "-" : TimeZoneUtil.FormatDual(c.AtUtc.Value);
                sb.AppendLine($"<tr><td>{H(c.ApiName)}</td><td class=\"n\">{c.MaxConcurrent}</td><td>{H(cat)}</td></tr>");
            }

            sb.AppendLine("</tbody></table>");
        });

        Section(sb, "8. SQL / Dependency Findings", () =>
        {
            if (report.SqlFindings.Count == 0)
            {
                sb.AppendLine("<p class=\"muted\">No SQL fingerprints matched.</p>");
                return;
            }

            sb.AppendLine("<ul>");
            foreach (var s in report.SqlFindings)
            {
                sb.AppendLine($"<li><strong>{H(s.Fingerprint)}</strong> ({H(s.Confidence.ToString())}): {H(s.Summary)} (n={s.SampleCount})");
                if (!string.IsNullOrWhiteSpace(s.SampleData))
                {
                    sb.AppendLine($"<br /><code>{H(s.SampleData)}</code>");
                }

                sb.AppendLine("</li>");
            }

            sb.AppendLine("</ul>");
        });

        Section(sb, "9. Gap Analysis", () =>
        {
            sb.AppendLine(
                "<table><thead><tr><th>Operation</th><th>Request</th><th>Req ms</th><th>Dep ms</th><th>Unexplained ms</th><th>Unexpl%</th></tr></thead><tbody>");
            foreach (var g in report.GapSamples.Take(15))
            {
                sb.AppendLine(
                    $"<tr><td><code>{H(g.OperationId)}</code></td><td>{H(g.RequestName)}</td><td class=\"n\">{g.RequestDurationMs:0}</td><td class=\"n\">{g.DependencyDurationMs:0}</td><td class=\"n\">{g.UnexplainedMs:0}</td><td class=\"n\">{g.UnexplainedPct:0.0}</td></tr>");
            }

            sb.AppendLine("</tbody></table>");
        });

        Section(sb, "10. Exceptions / Recycles / Auto-Heal", () =>
        {
            if (report.Exceptions.Count == 0)
            {
                sb.AppendLine("<p class=\"muted\">No exceptions in window.</p>");
                return;
            }

            sb.AppendLine("<ul>");
            foreach (var e in report.Exceptions.Take(20))
            {
                sb.AppendLine(
                    $"<li>{H(TimeZoneUtil.FormatDual(e.TimestampUtc))} — <code>{H(e.Type)}</code>: {H(e.Message)}</li>");
            }

            sb.AppendLine("</ul>");
        });

        Section(sb, "11. Competing Candidates", () =>
        {
            if (report.CompetingCandidates.Count == 0)
            {
                sb.AppendLine("<p class=\"muted\">None classified as long-lived or cheap high-volume.</p>");
                return;
            }

            sb.AppendLine("<ul>");
            foreach (var c in report.CompetingCandidates)
            {
                sb.AppendLine(
                    $"<li>{H(c.Name)} ({H(c.Classification.ToString())}) count={c.Count}, totalMs={c.TotalDurationMs:0}</li>");
            }

            sb.AppendLine("</ul>");
        });

        Section(sb, "12. Root Cause Classification", () =>
        {
            if (report.Findings.Count == 0)
            {
                sb.AppendLine("<p class=\"muted\">No findings.</p>");
                return;
            }

            foreach (var f in report.Findings)
            {
                sb.AppendLine($"<h3><span class=\"badge conf-{H(f.Confidence.ToString())}\">{H(f.Confidence.ToString())}</span> {H(f.Title)}</h3>");
                sb.AppendLine($"<p>{H(f.Summary)}</p>");
                if (!string.IsNullOrWhiteSpace(f.DisproofCriteria))
                {
                    sb.AppendLine($"<p><em>Disproof:</em> {H(f.DisproofCriteria)}</p>");
                }

                if (!string.IsNullOrWhiteSpace(f.PlaybookId))
                {
                    sb.AppendLine($"<p>Playbook: <code>{H(f.PlaybookId)}</code></p>");
                }
            }
        });

        Section(sb, "13. Final RCA Conclusion", () =>
        {
            sb.AppendLine($"<p class=\"conclusion\">{H(report.FinalConclusion)}</p>");
        });

        Section(sb, "14. Recommended Fix / Next Steps", () =>
        {
            sb.AppendLine("<ul>");
            foreach (var a in report.RecommendedActions)
            {
                sb.AppendLine($"<li>{H(a)}</li>");
            }

            sb.AppendLine("</ul>");
        });

        Section(sb, "15. Evidence catalog", () =>
        {
            sb.AppendLine("<ul>");
            foreach (var e in report.Evidence)
            {
                sb.AppendLine($"<li><code>{H(e.Id)}</code> ({H(e.Kind)}): {H(e.Description)}</li>");
            }

            sb.AppendLine("</ul>");
        });

        if (report.Warnings.Count > 0)
        {
            Section(sb, "Warnings", () =>
            {
                sb.AppendLine("<ul class=\"warnings\">");
                foreach (var w in report.Warnings)
                {
                    sb.AppendLine($"<li>{H(w)}</li>");
                }

                sb.AppendLine("</ul>");
            });
        }

        sb.AppendLine("</article></body></html>");
        return sb.ToString();
    }

    private static void WriteTenantTable(StringBuilder sb, RcaReport report)
    {
        sb.AppendLine("<table><thead><tr><th>Tenant</th><th>Source</th><th>Count</th><th>Total ms</th><th>Top API</th></tr></thead><tbody>");
        foreach (var t in report.Tenants)
        {
            sb.AppendLine(
                $"<tr><td>{H(t.TenantKey)}</td><td>{H(t.Source)}</td><td class=\"n\">{t.RequestCount}</td><td class=\"n\">{t.TotalDurationMs:0}</td><td>{H(t.TopApi)}</td></tr>");
        }

        sb.AppendLine("</tbody></table>");
    }

    private static void Section(StringBuilder sb, string title, Action body)
    {
        sb.AppendLine($"<section><h2>{H(title)}</h2>");
        body();
        sb.AppendLine("</section>");
    }

    private static string H(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

    private const string Css = """
        :root { color-scheme: light; }
        body { font-family: "Segoe UI", system-ui, sans-serif; margin: 0; padding: 1.5rem; color: #122018; background: #fff; line-height: 1.45; }
        h1 { font-size: 1.6rem; margin: 0 0 0.35rem; }
        h2 { font-size: 1.15rem; margin: 1.4rem 0 0.6rem; border-bottom: 1px solid #d5e3db; padding-bottom: 0.25rem; }
        h3 { font-size: 1rem; margin: 0.9rem 0 0.35rem; }
        .meta, .muted { color: #5b6b62; font-size: 0.92rem; }
        .conclusion { font-size: 1.05rem; font-weight: 600; }
        table { width: 100%; border-collapse: collapse; font-size: 0.86rem; margin: 0.4rem 0 0.8rem; }
        th, td { border: 1px solid #d5e3db; padding: 0.35rem 0.45rem; text-align: left; vertical-align: top; }
        th { background: #eef6f1; }
        td.n { text-align: right; font-variant-numeric: tabular-nums; }
        code { font-family: ui-monospace, Consolas, monospace; font-size: 0.84em; word-break: break-all; }
        ul { margin: 0.35rem 0 0.8rem; padding-left: 1.2rem; }
        .badge { display: inline-block; padding: 0.1rem 0.45rem; border-radius: 999px; font-size: 0.75rem; font-weight: 700; margin-right: 0.35rem; background: #e7eee9; }
        .conf-Confirmed { background: #c8f0d8; color: #0b5c32; }
        .conf-StronglySupported { background: #dcecff; color: #0b3d73; }
        .conf-Amplifier { background: #efe4ff; color: #4a2a7a; }
        .conf-RecoveryMechanism { background: #e4f3ff; color: #0b4a6a; }
        .conf-NotAvailable, .conf-NotProven { background: #f3e7c8; color: #6a4b00; }
        .warnings { color: #8a5a00; }
        @media print {
          body { padding: 0; }
          h2 { break-after: avoid; }
          table, tr, li { break-inside: avoid; }
        }
        """;
}
