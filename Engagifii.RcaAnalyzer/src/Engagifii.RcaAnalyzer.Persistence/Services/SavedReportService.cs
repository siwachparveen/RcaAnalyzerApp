using Engagifii.RcaAnalyzer.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Engagifii.RcaAnalyzer.Persistence.Services;

public interface ISavedReportService
{
    Task<SavedRcaReport> SaveAsync(SaveReportRequest request, CancellationToken cancellationToken = default);
    Task<SavedRcaReport?> GetAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SavedRcaReport>> ListAsync(SavedReportQuery query, CancellationToken cancellationToken = default);
    Task RenameAsync(Guid id, string title, Guid actorUserId, string actorName, CancellationToken cancellationToken = default);
    Task SetTagsAsync(Guid id, IEnumerable<string> tags, Guid actorUserId, string actorName, CancellationToken cancellationToken = default);
    Task ArchiveAsync(Guid id, Guid actorUserId, string actorName, CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid id, Guid actorUserId, string actorName, CancellationToken cancellationToken = default);
}

public sealed class SaveReportRequest
{
    public required Guid AnalysisRunId { get; init; }
    public required Guid CreatedByUserId { get; init; }
    public required string CreatedByUserName { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
}

public sealed class SavedReportQuery
{
    public string? Search { get; init; }
    public bool IncludeArchived { get; init; }
    public int Take { get; init; } = 100;
}

public sealed class SavedReportService : ISavedReportService
{
    private readonly RcaDbContext _db;
    private readonly IAuditService _audit;

    public SavedReportService(RcaDbContext db, IAuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    public async Task<SavedRcaReport> SaveAsync(SaveReportRequest request, CancellationToken cancellationToken = default)
    {
        var run = await _db.AnalysisRuns.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == request.AnalysisRunId, cancellationToken)
            ?? throw new InvalidOperationException("Analysis run not found.");

        if (run.Status != AnalysisRunStatus.Completed)
        {
            throw new InvalidOperationException("Only completed analyses can be saved as reports.");
        }

        var existing = await _db.SavedReports
            .FirstOrDefaultAsync(r => r.AnalysisRunId == request.AnalysisRunId && !r.IsArchived, cancellationToken);

        if (existing is not null)
        {
            existing.Title = request.Title.Trim();
            existing.Description = request.Description?.Trim();
            existing.SetTags(request.Tags);
            existing.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);

            await _audit.WriteAsync(new AuditWriteRequest
            {
                UserId = request.CreatedByUserId,
                UserDisplayName = request.CreatedByUserName,
                Action = AuditActions.ReportSaved,
                Resource = existing.Title,
                ResourceId = existing.Id.ToString(),
                Environment = run.Environment,
                Success = true,
                Result = "Updated"
            }, cancellationToken);

            return existing;
        }

        var report = new SavedRcaReport
        {
            AnalysisRunId = request.AnalysisRunId,
            CreatedByUserId = request.CreatedByUserId,
            Title = request.Title.Trim(),
            Description = request.Description?.Trim()
        };
        report.SetTags(request.Tags);

        _db.SavedReports.Add(report);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = request.CreatedByUserId,
            UserDisplayName = request.CreatedByUserName,
            Action = AuditActions.ReportSaved,
            Resource = report.Title,
            ResourceId = report.Id.ToString(),
            Environment = run.Environment,
            Success = true,
            Result = "Created"
        }, cancellationToken);

        return report;
    }

    public Task<SavedRcaReport?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        _db.SavedReports.AsNoTracking()
            .Include(r => r.AnalysisRun)
            .Include(r => r.CreatedByUser)
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public async Task<IReadOnlyList<SavedRcaReport>> ListAsync(SavedReportQuery query, CancellationToken cancellationToken = default)
    {
        var q = _db.SavedReports.AsNoTracking()
            .Include(r => r.AnalysisRun)
            .Include(r => r.CreatedByUser)
            .AsQueryable();

        if (!query.IncludeArchived)
        {
            q = q.Where(r => !r.IsArchived);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var s = query.Search.Trim();
            q = q.Where(r => r.Title.Contains(s) ||
                             (r.Description != null && r.Description.Contains(s)) ||
                             r.TagsCsv.Contains(s) ||
                             (r.AnalysisRun != null && r.AnalysisRun.ResourceName.Contains(s)));
        }

        var rows = await q
            .Take(Math.Clamp(query.Take, 1, 500) * 2)
            .ToListAsync(cancellationToken);

        return rows
            .OrderByDescending(r => r.UpdatedAtUtc)
            .Take(Math.Clamp(query.Take, 1, 500))
            .ToList();
    }

    public async Task RenameAsync(Guid id, string title, Guid actorUserId, string actorName, CancellationToken cancellationToken = default)
    {
        var report = await _db.SavedReports.FirstOrDefaultAsync(r => r.Id == id, cancellationToken)
            ?? throw new InvalidOperationException("Report not found.");
        report.Title = title.Trim();
        report.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetTagsAsync(Guid id, IEnumerable<string> tags, Guid actorUserId, string actorName, CancellationToken cancellationToken = default)
    {
        var report = await _db.SavedReports.FirstOrDefaultAsync(r => r.Id == id, cancellationToken)
            ?? throw new InvalidOperationException("Report not found.");
        report.SetTags(tags);
        report.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task ArchiveAsync(Guid id, Guid actorUserId, string actorName, CancellationToken cancellationToken = default)
    {
        var report = await _db.SavedReports.FirstOrDefaultAsync(r => r.Id == id, cancellationToken)
            ?? throw new InvalidOperationException("Report not found.");
        report.IsArchived = true;
        report.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = actorUserId,
            UserDisplayName = actorName,
            Action = AuditActions.ReportArchived,
            Resource = report.Title,
            ResourceId = report.Id.ToString(),
            Success = true
        }, cancellationToken);
    }

    public async Task DeleteAsync(Guid id, Guid actorUserId, string actorName, CancellationToken cancellationToken = default)
    {
        var report = await _db.SavedReports.FirstOrDefaultAsync(r => r.Id == id, cancellationToken)
            ?? throw new InvalidOperationException("Report not found.");
        var title = report.Title;
        _db.SavedReports.Remove(report);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = actorUserId,
            UserDisplayName = actorName,
            Action = AuditActions.ReportDeleted,
            Resource = title,
            ResourceId = id.ToString(),
            Success = true
        }, cancellationToken);
    }
}
