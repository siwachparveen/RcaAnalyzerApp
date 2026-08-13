namespace Engagifii.RcaAnalyzer.Persistence.Entities;

/// <summary>Metadata for a screenshot-assisted analysis. Binary content lives in blob/local storage.</summary>
public sealed class ScreenshotAnalysis
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UploadedByUserId { get; set; }
    public AppUser? UploadedByUser { get; set; }
    public Guid? AnalysisRunId { get; set; }
    public AnalysisRun? AnalysisRun { get; set; }

    public string StorageKey { get; set; } = string.Empty;
    public string OriginalFileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public DateTimeOffset UploadedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public string ExtractionStatus { get; set; } = "Pending";
    public string ValidationStatus { get; set; } = "NotValidated";
    public string? ExtractedContextJson { get; set; }
    public string? ValidationResultJson { get; set; }
    public string? EditedContextJson { get; set; }
    public string? MatchedResourceJson { get; set; }

    public string? Environment { get; set; }
    public string? CorrelationId { get; set; }
    public string? OverrideReason { get; set; }
    public string ProviderName { get; set; } = string.Empty;
}
