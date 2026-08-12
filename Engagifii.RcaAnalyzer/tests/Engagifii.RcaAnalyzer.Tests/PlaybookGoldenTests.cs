using Engagifii.RcaAnalyzer.Application;
using Engagifii.RcaAnalyzer.Domain;
using Engagifii.RcaAnalyzer.Reporting;
using Engagifii.RcaAnalyzer.Tests.Fixtures;

namespace Engagifii.RcaAnalyzer.Tests;

public class TimeZoneUtilTests
{
    [Fact]
    public void Ist_naive_local_converts_to_utc()
    {
        var utc = TimeZoneUtil.ParseToUtc("2026-08-12T17:19:00", DisplayTimeZone.Ist);
        Assert.Equal(new DateTimeOffset(2026, 8, 12, 11, 49, 0, TimeSpan.Zero), utc);
    }

    [Fact]
    public void Explicit_Z_overrides_display_tz()
    {
        var utc = TimeZoneUtil.ParseToUtc("2026-08-10T20:12:00Z", DisplayTimeZone.Ist);
        Assert.Equal(new DateTimeOffset(2026, 8, 10, 20, 12, 0, TimeSpan.Zero), utc);
    }
}

public class PlaybookGoldenTests
{
    [Fact]
    public void Crm_fixture_matches_UpdateOrderSequence_conclusion()
    {
        var orch = new AnalysisOrchestrator(
            resolver: null!,
            metrics: null!,
            appInsights: null!);

        var report = orch.BuildReport(IncidentFixtures.CrmUpdateOrderSequence());

        Assert.Contains(report.Findings, f => f.PlaybookId == "PB-CRM-UpdateOrderSequence" && f.Id.Contains("primary"));
        Assert.Contains(report.Findings, f => f.Confidence == Confidence.NotAvailable);
        Assert.Contains(report.SqlFindings, s => s.Fingerprint == "TenantPositionMaster-full-scan");
        Assert.Contains(report.CompetingCandidates, c => c.Classification == ApiClassification.LongLivedConnection);
        Assert.False(report.TenantAttributionAvailable);
        Assert.Contains("UpdateOrderSequence", report.FinalConclusion, StringComparison.OrdinalIgnoreCase);

        var primary = Assert.Single(report.TopApis.Where(a => a.Classification == ApiClassification.PrimarySuspect));
        Assert.Contains("UpdateOrderSequence", primary.Name, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(report.Timeline, t => t.Title.Contains("UpdateOrderSequence", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(report.GapSamples, g => g.RequestName.Contains("/notify", StringComparison.OrdinalIgnoreCase));
        // Window may still list tenants from other APIs, but attribution flag stays false for trigger.
        Assert.Contains(report.Tenants, t => t.TenantKey == "tenant-other");
    }

    [Fact]
    public void Auth_fixture_matches_GetAllRoles_conclusion()
    {
        var orch = new AnalysisOrchestrator(
            resolver: null!,
            metrics: null!,
            appInsights: null!);

        var report = orch.BuildReport(IncidentFixtures.AuthGetAllRoles());

        Assert.Contains(report.Findings, f => f.PlaybookId == "PB-Auth-GetAllRoles" && f.Id.Contains("primary"));
        Assert.Contains(report.Findings, f => f.Id.Contains("tenant"));
        Assert.True(report.TenantAttributionAvailable);
        Assert.Contains(report.Tenants, t => t.TenantKey.Equals("productperfection", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("GetAllRoles", report.FinalConclusion, StringComparison.OrdinalIgnoreCase);

        var primaryApi = Assert.Single(report.TopApis.Where(a => a.Classification == ApiClassification.PrimarySuspect));
        Assert.Contains("GetAllRoles", primaryApi.Name, StringComparison.OrdinalIgnoreCase);
        Assert.True(primaryApi.AvgUnexplainedPct > 60);
    }

    [Fact]
    public void Markdown_and_json_export_roundtrip_shape()
    {
        var orch = new AnalysisOrchestrator(null!, null!, null!);
        var report = orch.BuildReport(IncidentFixtures.AuthGetAllRoles());

        var md = new MarkdownReportExporter().Render(report);
        var json = new JsonReportExporter().Render(report);

        Assert.Contains("## 1. Executive Summary", md);
        Assert.Contains("## 13. Final RCA Conclusion", md);
        Assert.Contains("GetAllRoles", json);
        Assert.DoesNotContain("InstrumentationKey=", md);
        Assert.DoesNotContain("SharedAccessKey=", json);
    }
}

public class SecretRedactorTests
{
    [Fact]
    public void Redacts_connection_string_shaped_values()
    {
        var redacted = SecretRedactor.RedactSetting(
            "APPLICATIONINSIGHTS_CONNECTION_STRING",
            "InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint=https://example");
        Assert.Equal("[REDACTED]", redacted);
    }
}
