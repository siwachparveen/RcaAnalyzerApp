using System.Text.Json;
using Engagifii.RcaAnalyzer.Domain;
using Engagifii.RcaAnalyzer.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Engagifii.RcaAnalyzer.Persistence.Services;

public interface IAnalysisHistoryService
{
    Task<AnalysisRun> StartAsync(StartAnalysisRequest request, CancellationToken cancellationToken = default);
    Task CompleteAsync(Guid runId, RcaReport report, string confidenceLabel, CancellationToken cancellationToken = default);
    Task FailAsync(Guid runId, string errorMessage, CancellationToken cancellationToken = default);
    Task<AnalysisRun?> GetAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AnalysisRun>> QueryAsync(AnalysisHistoryQuery query, CancellationToken cancellationToken = default);
    Task RecordViewAsync(Guid runId, Guid? userId, string? userName, CancellationToken cancellationToken = default);
    Task RecordExportAsync(Guid? runId, string format, Guid? userId, string? userName, string? resource, CancellationToken cancellationToken = default);
}

public sealed class StartAnalysisRequest
{
    public required Guid UserId { get; init; }
    public required string UserDisplayName { get; init; }
    public required AnalysisRequest AnalysisRequest { get; init; }
    public required string ResourceName { get; init; }
    public required string ResourceType { get; init; }
    public string Environment { get; init; } = string.Empty;
    public string? CorrelationId { get; init; }
    public string AnalysisSource { get; init; } = "Manual";
    public Guid? ScreenshotAnalysisId { get; init; }
}

public sealed class AnalysisHistoryQuery
{
    public string? Search { get; init; }
    public string? Environment { get; init; }
    public AnalysisRunStatus? Status { get; init; }
    public DateTimeOffset? FromUtc { get; init; }
    public int Take { get; init; } = 100;
}

public sealed class AnalysisHistoryService : IAnalysisHistoryService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly RcaDbContext _db;
    private readonly IAuditService _audit;

    public AnalysisHistoryService(RcaDbContext db, IAuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    public async Task<AnalysisRun> StartAsync(StartAnalysisRequest request, CancellationToken cancellationToken = default)
    {
        var run = new AnalysisRun
        {
            UserId = request.UserId,
            ResourceName = request.ResourceName,
            ResourceType = request.ResourceType,
            ResourceGroup = request.AnalysisRequest.ResourceGroup,
            SubscriptionId = request.AnalysisRequest.SubscriptionId,
            Environment = request.Environment,
            WindowStartUtc = request.AnalysisRequest.StartUtc,
            WindowEndUtc = request.AnalysisRequest.EndUtc,
            Timezone = request.AnalysisRequest.DisplayTimeZone == DisplayTimeZone.Ist ? "IST" : "UTC",
            Status = AnalysisRunStatus.Running,
            RequestJson = JsonSerializer.Serialize(request.AnalysisRequest, JsonOptions),
            CorrelationId = request.CorrelationId ?? Guid.NewGuid().ToString("N"),
            AnalysisSource = string.IsNullOrWhiteSpace(request.AnalysisSource) ? "Manual" : request.AnalysisSource,
            ScreenshotAnalysisId = request.ScreenshotAnalysisId
        };

        _db.AnalysisRuns.Add(run);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = request.UserId,
            UserDisplayName = request.UserDisplayName,
            Action = AuditActions.AnalysisStarted,
            Resource = run.ResourceName,
            ResourceId = run.Id.ToString(),
            Environment = run.Environment,
            CorrelationId = run.CorrelationId,
            Success = true
        }, cancellationToken);

        return run;
    }

    public async Task CompleteAsync(Guid runId, RcaReport report, string confidenceLabel, CancellationToken cancellationToken = default)
    {
        var run = await _db.AnalysisRuns.FirstOrDefaultAsync(r => r.Id == runId, cancellationToken)
            ?? throw new InvalidOperationException("Analysis run not found.");

        run.Status = AnalysisRunStatus.Completed;
        run.CompletedAtUtc = DateTimeOffset.UtcNow;
        run.DurationSeconds = (int)Math.Max(0, (run.CompletedAtUtc.Value - run.CreatedAtUtc).TotalSeconds);
        run.ConfidenceLabel = confidenceLabel;
        run.RcaResult = confidenceLabel;
        run.FinalConclusion = Truncate(report.FinalConclusion, 2000);
        run.ReportJson = JsonSerializer.Serialize(report, JsonOptions);
        await _db.SaveChangesAsync(cancellationToken);

        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == run.UserId, cancellationToken);
        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = run.UserId,
            UserDisplayName = user?.DisplayName,
            Action = AuditActions.AnalysisCompleted,
            Resource = run.ResourceName,
            ResourceId = run.Id.ToString(),
            Environment = run.Environment,
            CorrelationId = run.CorrelationId,
            Success = true,
            Result = confidenceLabel,
            Details = $"Duration: {run.DurationSeconds} seconds"
        }, cancellationToken);
    }

    public async Task FailAsync(Guid runId, string errorMessage, CancellationToken cancellationToken = default)
    {
        var run = await _db.AnalysisRuns.FirstOrDefaultAsync(r => r.Id == runId, cancellationToken)
            ?? throw new InvalidOperationException("Analysis run not found.");

        run.Status = AnalysisRunStatus.Failed;
        run.CompletedAtUtc = DateTimeOffset.UtcNow;
        run.DurationSeconds = (int)Math.Max(0, (run.CompletedAtUtc.Value - run.CreatedAtUtc).TotalSeconds);
        run.ErrorMessage = Truncate(errorMessage, 2000);
        await _db.SaveChangesAsync(cancellationToken);

        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == run.UserId, cancellationToken);
        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = run.UserId,
            UserDisplayName = user?.DisplayName,
            Action = AuditActions.AnalysisFailed,
            Resource = run.ResourceName,
            ResourceId = run.Id.ToString(),
            Environment = run.Environment,
            CorrelationId = run.CorrelationId,
            Success = false,
            Result = "Failed",
            Details = Truncate(errorMessage, 500)
        }, cancellationToken);
    }

    public Task<AnalysisRun?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        _db.AnalysisRuns.AsNoTracking()
            .Include(r => r.User)
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public async Task<IReadOnlyList<AnalysisRun>> QueryAsync(AnalysisHistoryQuery query, CancellationToken cancellationToken = default)
    {
        var q = _db.AnalysisRuns.AsNoTracking().Include(r => r.User).AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var s = query.Search.Trim();
            q = q.Where(r => r.ResourceName.Contains(s) ||
                             (r.FinalConclusion != null && r.FinalConclusion.Contains(s)) ||
                             (r.RcaResult != null && r.RcaResult.Contains(s)));
        }

        if (!string.IsNullOrWhiteSpace(query.Environment))
        {
            q = q.Where(r => r.Environment == query.Environment);
        }

        if (query.Status is not null)
        {
            q = q.Where(r => r.Status == query.Status);
        }

        if (query.FromUtc is not null)
        {
            q = q.Where(r => r.CreatedAtUtc >= query.FromUtc);
        }

        var rows = await q
            .Take(Math.Clamp(query.Take, 1, 500) * 2)
            .ToListAsync(cancellationToken);

        return rows
            .OrderByDescending(r => r.CreatedAtUtc)
            .Take(Math.Clamp(query.Take, 1, 500))
            .ToList();
    }

    public async Task RecordViewAsync(Guid runId, Guid? userId, string? userName, CancellationToken cancellationToken = default)
    {
        var run = await _db.AnalysisRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, cancellationToken);
        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = userId,
            UserDisplayName = userName,
            Action = AuditActions.ReportViewed,
            Resource = run?.ResourceName,
            ResourceId = runId.ToString(),
            Environment = run?.Environment,
            Success = true
        }, cancellationToken);
    }

    public async Task RecordExportAsync(Guid? runId, string format, Guid? userId, string? userName, string? resource, CancellationToken cancellationToken = default)
    {
        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = userId,
            UserDisplayName = userName,
            Action = AuditActions.ReportExported,
            Resource = resource,
            ResourceId = runId?.ToString(),
            Success = true,
            Result = format
        }, cancellationToken);
    }

    private static string? Truncate(string? value, int max) =>
        value is null || value.Length <= max ? value : value[..max];
}
