namespace Engagifii.RcaAnalyzer.Persistence.Entities;

public sealed class AppUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ExternalSubjectId { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? Organization { get; set; }
    public string AuthenticationProvider { get; set; } = "Development";
    public string Role { get; set; } = AppRoles.Viewer;
    public bool IsDisabled { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastLoginAtUtc { get; set; }

    public ICollection<AnalysisRun> AnalysisRuns { get; set; } = new List<AnalysisRun>();
    public ICollection<SavedRcaReport> SavedReports { get; set; } = new List<SavedRcaReport>();
}

public static class AppRoles
{
    public const string Administrator = "Administrator";
    public const string Engineer = "Engineer";
    public const string Viewer = "Viewer";

    public static readonly IReadOnlyList<string> All = [Administrator, Engineer, Viewer];

    public static bool IsValid(string role) =>
        All.Contains(role, StringComparer.OrdinalIgnoreCase);

    public static string Normalize(string role) =>
        All.First(r => r.Equals(role, StringComparison.OrdinalIgnoreCase));
}
