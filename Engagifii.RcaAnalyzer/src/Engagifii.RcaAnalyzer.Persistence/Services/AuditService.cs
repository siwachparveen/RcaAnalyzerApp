using Engagifii.RcaAnalyzer.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Engagifii.RcaAnalyzer.Persistence.Services;

public interface IAuditService
{
    Task WriteAsync(AuditWriteRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AuditLogEntry>> QueryAsync(AuditQuery query, CancellationToken cancellationToken = default);
    Task<string> ExportCsvAsync(AuditQuery query, CancellationToken cancellationToken = default);
}

public sealed class AuditWriteRequest
{
    public Guid? UserId { get; init; }
    public string? UserDisplayName { get; init; }
    public required string Action { get; init; }
    public string? ResourceType { get; init; }
    public string? Resource { get; init; }
    public string? ResourceId { get; init; }
    public string? Environment { get; init; }
    public bool Success { get; init; } = true;
    public string? Result { get; init; }
    public string? IpAddress { get; init; }
    public string? UserAgent { get; init; }
    public string? CorrelationId { get; init; }
    public string? Details { get; init; }
}

public sealed record AuditQuery
{
    public DateTimeOffset? FromUtc { get; init; }
    public DateTimeOffset? ToUtc { get; init; }
    public string? User { get; init; }
    public string? Action { get; init; }
    public string? Resource { get; init; }
    public string? Environment { get; init; }
    public bool? Success { get; init; }
    public int Take { get; init; } = 200;
}

public sealed class AuditService : IAuditService
{
    private readonly RcaDbContext _db;

    public AuditService(RcaDbContext db) => _db = db;

    public async Task WriteAsync(AuditWriteRequest request, CancellationToken cancellationToken = default)
    {
        _db.AuditLogs.Add(new AuditLogEntry
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            UserId = request.UserId,
            UserDisplayName = Truncate(AuditSecretScrubber.Scrub(request.UserDisplayName), 200),
            Action = Truncate(request.Action, 100) ?? "UNKNOWN",
            ResourceType = Truncate(request.ResourceType, 100),
            Resource = Truncate(AuditSecretScrubber.Scrub(request.Resource), 300),
            ResourceId = Truncate(request.ResourceId, 100),
            Environment = Truncate(request.Environment, 64),
            Success = request.Success,
            Result = Truncate(AuditSecretScrubber.Scrub(request.Result), 200),
            IpAddress = Truncate(request.IpAddress, 64),
            UserAgent = Truncate(AuditSecretScrubber.Scrub(request.UserAgent), 400),
            CorrelationId = Truncate(request.CorrelationId, 64),
            Details = Truncate(AuditSecretScrubber.Scrub(request.Details), 4000)
        });
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AuditLogEntry>> QueryAsync(AuditQuery query, CancellationToken cancellationToken = default)
    {
        var rows = await ApplyFilters(_db.AuditLogs.AsNoTracking(), query)
            .Take(Math.Clamp(query.Take, 1, 2000) * 2)
            .ToListAsync(cancellationToken);
        return rows
            .OrderByDescending(x => x.TimestampUtc)
            .Take(Math.Clamp(query.Take, 1, 2000))
            .ToList();
    }

    public async Task<string> ExportCsvAsync(AuditQuery query, CancellationToken cancellationToken = default)
    {
        var rows = await QueryAsync(query with { Take = 2000 }, cancellationToken);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("TimestampUtc,User,Action,ResourceType,Resource,ResourceId,Environment,Success,Result,CorrelationId,Details");
        foreach (var r in rows)
        {
            sb.AppendLine(string.Join(',',
                Csv(r.TimestampUtc.ToString("O")),
                Csv(r.UserDisplayName),
                Csv(r.Action),
                Csv(r.ResourceType),
                Csv(r.Resource),
                Csv(r.ResourceId),
                Csv(r.Environment),
                r.Success ? "true" : "false",
                Csv(r.Result),
                Csv(r.CorrelationId),
                Csv(r.Details)));
        }

        return sb.ToString();
    }

    private static IQueryable<AuditLogEntry> ApplyFilters(IQueryable<AuditLogEntry> q, AuditQuery query)
    {
        if (query.FromUtc is not null)
        {
            q = q.Where(x => x.TimestampUtc >= query.FromUtc);
        }

        if (query.ToUtc is not null)
        {
            q = q.Where(x => x.TimestampUtc <= query.ToUtc);
        }

        if (!string.IsNullOrWhiteSpace(query.User))
        {
            var u = query.User.Trim();
            q = q.Where(x => x.UserDisplayName != null && x.UserDisplayName.Contains(u));
        }

        if (!string.IsNullOrWhiteSpace(query.Action))
        {
            var a = query.Action.Trim();
            q = q.Where(x => x.Action.Contains(a));
        }

        if (!string.IsNullOrWhiteSpace(query.Resource))
        {
            var r = query.Resource.Trim();
            q = q.Where(x => x.Resource != null && x.Resource.Contains(r));
        }

        if (!string.IsNullOrWhiteSpace(query.Environment))
        {
            q = q.Where(x => x.Environment == query.Environment);
        }

        if (query.Success is not null)
        {
            q = q.Where(x => x.Success == query.Success);
        }

        return q;
    }

    private static string? Truncate(string? value, int max) =>
        value is null || value.Length <= max ? value : value[..max];

    private static string Csv(string? value)
    {
        value ??= "";
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }

        return value;
    }
}
