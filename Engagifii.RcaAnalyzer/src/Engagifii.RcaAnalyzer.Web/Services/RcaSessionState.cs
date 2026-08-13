using Engagifii.RcaAnalyzer.Azure;
using Engagifii.RcaAnalyzer.Domain;
using Engagifii.RcaAnalyzer.Domain.Screenshot;

namespace Engagifii.RcaAnalyzer.Web.Services;

/// <summary>
/// Per-circuit state shared between the analysis configuration page and the report page,
/// so navigating between them keeps the selected window, Azure target and last report.
/// </summary>
public sealed class RcaSessionState
{
    // —— Time window ——
    public DisplayTimeZone DisplayTz { get; set; } = DisplayTimeZone.Ist;
    public DateOnly? FromDate { get; set; }
    public TimeOnly? FromTime { get; set; }
    public DateOnly? ToDate { get; set; }
    public TimeOnly? ToTime { get; set; }
    public int PeakPlusMinusMinutes { get; set; } = 2;
    public bool WindowInitialized { get; set; }

    // —— Azure target ——
    public TargetKind TargetKind { get; set; } = TargetKind.AppServicePlan;
    public string SelectedScopeKey { get; set; } = "";
    public string SelectedResourceId { get; set; } = "";
    public string ResourceFilter { get; set; } = "";
    public string AppliedResourceFilter { get; set; } = "";
    public string SelectedHostedAppName { get; set; } = "";
    public string SelectedAppInsightsId { get; set; } = "";
    public string AppInsightsFilter { get; set; } = "";
    public ResourceCatalog? Catalog { get; set; }
    public List<string> CatalogWarnings { get; set; } = [];

    // —— Run / results ——
    public AnalysisRequest? PendingRequest { get; set; }
    public AnalysisRequest? LastRequest { get; set; }
    public string? LastTargetName { get; set; }
    public Guid? CurrentAnalysisRunId { get; set; }
    public Guid? CurrentSavedReportId { get; set; }
    public string? SelectedEnvironment { get; set; }
    public string? CurrentCorrelationId { get; set; }
    public RcaReport? Report { get; set; }
    public string MarkdownPreview { get; set; } = "";
    public string? HtmlPreview { get; set; }
    public string? JsonPreview { get; set; }
    public string? ErrorMessage { get; set; }

    // —— Screenshot-assisted analysis ——
    public Guid? ScreenshotAnalysisId { get; set; }
    public AnalysisSourceKind AnalysisSource { get; set; } = AnalysisSourceKind.Manual;
    public string? ScreenshotValidationStatus { get; set; }
    public string? ScreenshotMetricName { get; set; }
    public string? ScreenshotPeakValue { get; set; }
    public string? ScreenshotPeakTimeDisplay { get; set; }

    public bool HasReport => Report is not null;

    public void ClearResults()
    {
        Report = null;
        MarkdownPreview = "";
        HtmlPreview = null;
        JsonPreview = null;
        ErrorMessage = null;
        CurrentAnalysisRunId = null;
        CurrentSavedReportId = null;
        CurrentCorrelationId = null;
        ScreenshotAnalysisId = null;
        AnalysisSource = AnalysisSourceKind.Manual;
        ScreenshotValidationStatus = null;
        ScreenshotMetricName = null;
        ScreenshotPeakValue = null;
        ScreenshotPeakTimeDisplay = null;
    }
}
