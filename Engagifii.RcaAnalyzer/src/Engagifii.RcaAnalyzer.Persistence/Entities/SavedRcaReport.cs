namespace Engagifii.RcaAnalyzer.Persistence.Entities;

public sealed class SavedRcaReport
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AnalysisRunId { get; set; }
    public AnalysisRun? AnalysisRun { get; set; }
    public Guid CreatedByUserId { get; set; }
    public AppUser? CreatedByUser { get; set; }

    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string TagsCsv { get; set; } = string.Empty;
    public bool IsArchived { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public IReadOnlyList<string> GetTags() =>
        TagsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public void SetTags(IEnumerable<string> tags) =>
        TagsCsv = string.Join(',', tags
            .Select(t => t.Trim())
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase));
}
