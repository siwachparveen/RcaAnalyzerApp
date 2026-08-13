namespace Engagifii.RcaAnalyzer.Persistence.Entities;

public sealed class AuditLogEntry
{
    public long Id { get; set; }
    public DateTimeOffset TimestampUtc { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UserId { get; set; }
    public string? UserDisplayName { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? ResourceType { get; set; }
    public string? Resource { get; set; }
    public string? ResourceId { get; set; }
    public string? Environment { get; set; }
    public bool Success { get; set; } = true;
    public string? Result { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public string? CorrelationId { get; set; }
    public string? Details { get; set; }
}

public static class AuditActions
{
    public const string Login = "LOGIN";
    public const string Logout = "LOGOUT";
    public const string LoginFailure = "LOGIN_FAILURE";
    public const string AccessDenied = "ACCESS_DENIED";

    public const string AnalysisStarted = "RCA_ANALYSIS_STARTED";
    public const string AnalysisCompleted = "RCA_ANALYSIS_COMPLETED";
    public const string AnalysisFailed = "RCA_ANALYSIS_FAILED";
    public const string ReportViewed = "RCA_REPORT_VIEWED";
    public const string ReportExported = "RCA_REPORT_EXPORTED";
    public const string ReportSaved = "RCA_REPORT_SAVED";
    public const string ReportDeleted = "RCA_REPORT_DELETED";
    public const string ReportArchived = "RCA_REPORT_ARCHIVED";

    public const string AzureConnectionCreated = "AZURE_CONNECTION_CREATED";
    public const string AzureConnectionModified = "AZURE_CONNECTION_MODIFIED";
    public const string AzureConnectionDeleted = "AZURE_CONNECTION_DELETED";
    public const string AzureConnectionTested = "AZURE_CONNECTION_TESTED";

    public const string UserRoleChanged = "USER_ROLE_CHANGED";
    public const string UserDisabled = "USER_DISABLED";
    public const string UserEnabled = "USER_ENABLED";
    public const string UserEnvironmentGrantChanged = "USER_ENVIRONMENT_GRANT_CHANGED";

    public const string ScreenshotUploaded = "SCREENSHOT_UPLOADED";
    public const string ScreenshotContextExtracted = "SCREENSHOT_CONTEXT_EXTRACTED";
    public const string ScreenshotValidated = "SCREENSHOT_VALIDATED";
    public const string ScreenshotValidationFailed = "SCREENSHOT_VALIDATION_FAILED";
    public const string ScreenshotAnalysisStarted = "SCREENSHOT_ANALYSIS_STARTED";
    public const string ScreenshotAnalysisCompleted = "SCREENSHOT_ANALYSIS_COMPLETED";
    public const string ScreenshotValidationOverridden = "SCREENSHOT_VALIDATION_OVERRIDDEN";
}
