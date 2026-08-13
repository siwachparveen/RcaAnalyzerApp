namespace Engagifii.RcaAnalyzer.Domain.Screenshot;

/// <summary>Field-level extraction confidence. Never fabricate numeric scores.</summary>
public enum FieldDetectionStatus
{
    Detected,
    NotDetected,
    NeedsConfirmation
}

public enum ScreenshotExtractionStatus
{
    Pending,
    Extracted,
    Failed,
    NotConfigured
}

public enum ScreenshotValidationStatus
{
    NotValidated,
    Validated,
    PartiallyValidated,
    Mismatch,
    Overridden
}

public enum AnalysisSourceKind
{
    Manual,
    Screenshot
}

/// <summary>One extracted field with evidence; do not invent values.</summary>
public sealed class ExtractedField<T>
{
    public T? Value { get; init; }
    public FieldDetectionStatus Status { get; init; } = FieldDetectionStatus.NotDetected;
    public string? Evidence { get; init; }
    /// <summary>Optional provider-supplied confidence 0–1. Null when unknown — never fabricate.</summary>
    public double? ProviderConfidence { get; init; }

    public static ExtractedField<T> NotDetected(string? evidence = null) => new()
    {
        Status = FieldDetectionStatus.NotDetected,
        Evidence = evidence
    };

    public static ExtractedField<T> Detected(T value, string? evidence = null, double? confidence = null) => new()
    {
        Value = value,
        Status = FieldDetectionStatus.Detected,
        Evidence = evidence,
        ProviderConfidence = confidence
    };

    public static ExtractedField<T> NeedsConfirmation(T? value = default, string? evidence = null) => new()
    {
        Value = value,
        Status = FieldDetectionStatus.NeedsConfirmation,
        Evidence = evidence
    };
}

/// <summary>Structured context extracted from an Azure Portal screenshot. Not telemetry truth.</summary>
public sealed class ScreenshotAnalysisContext
{
    public ExtractedField<string> ResourceName { get; set; } = ExtractedField<string>.NotDetected();
    public ExtractedField<string> ResourceType { get; set; } = ExtractedField<string>.NotDetected();
    public ExtractedField<string> MetricName { get; set; } = ExtractedField<string>.NotDetected();
    public ExtractedField<string> MetricValue { get; set; } = ExtractedField<string>.NotDetected();
    public ExtractedField<string> PeakValue { get; set; } = ExtractedField<string>.NotDetected();
    public ExtractedField<string> PeakTimestampRaw { get; set; } = ExtractedField<string>.NotDetected();
    /// <summary>Resolved UTC peak when timezone + raw peak are confirmed. Null if not resolved.</summary>
    public DateTimeOffset? PeakTimestampUtc { get; set; }
    public FieldDetectionStatus PeakTimestampUtcStatus { get; set; } = FieldDetectionStatus.NotDetected;
    public DateTimeOffset? ChartStartUtc { get; set; }
    public DateTimeOffset? ChartEndUtc { get; set; }
    public ExtractedField<string> ChartRangeRaw { get; set; } = ExtractedField<string>.NotDetected();
    public ExtractedField<string> Timezone { get; set; } = ExtractedField<string>.NotDetected();
    public ExtractedField<string> Subscription { get; set; } = ExtractedField<string>.NotDetected();
    public ExtractedField<string> ResourceGroup { get; set; } = ExtractedField<string>.NotDetected();
    public ExtractedField<string> ApplicationInsightsName { get; set; } = ExtractedField<string>.NotDetected();
    public ExtractedField<string> ChartTitle { get; set; } = ExtractedField<string>.NotDetected();
    public ExtractedField<string> Aggregation { get; set; } = ExtractedField<string>.NotDetected();
    public ExtractedField<string> TimeGranularity { get; set; } = ExtractedField<string>.NotDetected();
    public ExtractedField<string> MetricNamespace { get; set; } = ExtractedField<string>.NotDetected();
    public List<string> DetectedFilters { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    public List<string> EvidenceNotes { get; set; } = [];
    public string? ProviderName { get; set; }
    public string? InferredEnvironmentHint { get; set; }
}

public sealed class ScreenshotValidationResult
{
    public ScreenshotValidationStatus OverallStatus { get; set; } = ScreenshotValidationStatus.NotValidated;
    public FieldValidationResult Resource { get; set; } = new();
    public FieldValidationResult Timestamp { get; set; } = new();
    public FieldValidationResult Metric { get; set; } = new();
    public FieldValidationResult Timezone { get; set; } = new();
    public string? ScreenshotPeakValue { get; set; }
    public string? AzurePeakValue { get; set; }
    public string? DifferenceSummary { get; set; }
    public string? Message { get; set; }
    public string? OverrideReason { get; set; }
}

public sealed class FieldValidationResult
{
    public ScreenshotValidationStatus Status { get; set; } = ScreenshotValidationStatus.NotValidated;
    public string? Detail { get; set; }
}

public sealed class ScreenshotResourceMatch
{
    public required string Name { get; init; }
    public required TargetKind Kind { get; init; }
    public required string SubscriptionId { get; init; }
    public required string ResourceGroup { get; init; }
    public string? ResourceId { get; init; }
    public string? Label { get; init; }
    public string? Environment { get; init; }
    public bool ExactNameMatch { get; init; }
    public string? SuggestedAppInsightsName { get; init; }
    public string? SuggestedAppInsightsResourceId { get; init; }
}
