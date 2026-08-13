namespace Engagifii.RcaAnalyzer.Persistence.Entities;

public sealed class AnalysisRun
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public AppUser? User { get; set; }

    public string ResourceName { get; set; } = string.Empty;
    public string ResourceType { get; set; } = string.Empty;
    public string? ResourceGroup { get; set; }
    public string? SubscriptionId { get; set; }
    public string Environment { get; set; } = AzureEnvironments.Production;
    public string? AzureConnectionId { get; set; }

    public DateTimeOffset WindowStartUtc { get; set; }
    public DateTimeOffset WindowEndUtc { get; set; }
    public string Timezone { get; set; } = "IST";

    public AnalysisRunStatus Status { get; set; } = AnalysisRunStatus.Running;
    public string? RcaResult { get; set; }
    public string? ConfidenceLabel { get; set; }
    public string? FinalConclusion { get; set; }
    public string? ErrorMessage { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public int? DurationSeconds { get; set; }

    /// <summary>Serialized AnalysisRequest JSON for context reproduction.</summary>
    public string RequestJson { get; set; } = "{}";

    /// <summary>Serialized RcaReport JSON when completed successfully.</summary>
    public string? ReportJson { get; set; }

    public string? CorrelationId { get; set; }

    /// <summary>Manual or Screenshot-assisted analysis source.</summary>
    public string AnalysisSource { get; set; } = "Manual";

    public Guid? ScreenshotAnalysisId { get; set; }

    public ICollection<SavedRcaReport> SavedReports { get; set; } = new List<SavedRcaReport>();
}

public enum AnalysisRunStatus
{
    Running = 0,
    Completed = 1,
    Failed = 2
}
