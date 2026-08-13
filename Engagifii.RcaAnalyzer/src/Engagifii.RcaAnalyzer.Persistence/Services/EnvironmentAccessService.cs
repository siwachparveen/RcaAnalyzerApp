using Engagifii.RcaAnalyzer.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Engagifii.RcaAnalyzer.Persistence.Services;

public interface IEnvironmentAccessService
{
    Task<IReadOnlyList<string>> GetAllowedEnvironmentsAsync(AppUser user, CancellationToken cancellationToken = default);
    Task EnsureCanAccessEnvironmentAsync(AppUser user, string environment, CancellationToken cancellationToken = default);
    Task EnsureCanAccessConnectionAsync(AppUser user, AzureConnection connection, CancellationToken cancellationToken = default);
    Task EnsureCanAccessSubscriptionAsync(AppUser user, string environment, string subscriptionId, CancellationToken cancellationToken = default);
    Task SetUserEnvironmentsAsync(Guid userId, IEnumerable<string> environments, Guid actorUserId, string actorName, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> GetUserEnvironmentsAsync(Guid userId, CancellationToken cancellationToken = default);
    Task BootstrapAdminEnvironmentsAsync(Guid userId, CancellationToken cancellationToken = default);
}

public sealed class EnvironmentAccessService : IEnvironmentAccessService
{
    private readonly RcaDbContext _db;
    private readonly IAuditService _audit;

    public EnvironmentAccessService(RcaDbContext db, IAuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    public async Task<IReadOnlyList<string>> GetAllowedEnvironmentsAsync(AppUser user, CancellationToken cancellationToken = default)
    {
        if (user.Role == AppRoles.Administrator)
        {
            return AzureEnvironments.All.ToList();
        }

        var grants = await _db.UserEnvironmentAccess.AsNoTracking()
            .Where(g => g.UserId == user.Id)
            .Select(g => g.Environment)
            .ToListAsync(cancellationToken);

        return grants
            .Where(e => AzureEnvironments.All.Contains(e, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(e => Array.IndexOf(AzureEnvironments.All.ToArray(), e))
            .ToList();
    }

    /// <summary>
    /// Administrators intentionally bypass environment grants and receive all environments
    /// (see <see cref="GetAllowedEnvironmentsAsync"/>). This is by design for ops/break-glass.
    /// </summary>
    public async Task EnsureCanAccessEnvironmentAsync(AppUser user, string environment, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(environment) ||
            !AzureEnvironments.All.Contains(environment, StringComparer.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Environment is not valid or was not selected.");
        }

        var allowed = await GetAllowedEnvironmentsAsync(user, cancellationToken);
        if (!allowed.Contains(environment, StringComparer.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException($"You are not authorized for environment '{environment}'.");
        }
    }

    public async Task EnsureCanAccessConnectionAsync(AppUser user, AzureConnection connection, CancellationToken cancellationToken = default)
    {
        await EnsureCanAccessEnvironmentAsync(user, connection.Environment, cancellationToken);
    }

    public async Task EnsureCanAccessSubscriptionAsync(
        AppUser user,
        string environment,
        string subscriptionId,
        CancellationToken cancellationToken = default)
    {
        await EnsureCanAccessEnvironmentAsync(user, environment, cancellationToken);

        if (user.Role == AppRoles.Administrator)
        {
            return;
        }

        var allowedSubs = await _db.AzureConnections.AsNoTracking()
            .Where(c => !c.IsArchived && c.Environment == environment)
            .Select(c => c.SubscriptionId)
            .ToListAsync(cancellationToken);

        // If connections exist for the environment, subscription must match one of them.
        if (allowedSubs.Count > 0 &&
            !allowedSubs.Contains(subscriptionId, StringComparer.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException(
                "You are not authorized to analyze resources in this Azure subscription for the selected environment.");
        }
    }

    public async Task<IReadOnlyList<string>> GetUserEnvironmentsAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await _db.UserEnvironmentAccess.AsNoTracking()
            .Where(g => g.UserId == userId)
            .Select(g => g.Environment)
            .ToListAsync(cancellationToken);

    public async Task SetUserEnvironmentsAsync(
        Guid userId,
        IEnumerable<string> environments,
        Guid actorUserId,
        string actorName,
        CancellationToken cancellationToken = default)
    {
        var normalized = environments
            .Select(e => e.Trim())
            .Where(e => AzureEnvironments.All.Contains(e, StringComparer.OrdinalIgnoreCase))
            .Select(e => AzureEnvironments.All.First(a => a.Equals(e, StringComparison.OrdinalIgnoreCase)))
            .Distinct()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var existing = await _db.UserEnvironmentAccess.Where(g => g.UserId == userId).ToListAsync(cancellationToken);
        _db.UserEnvironmentAccess.RemoveRange(existing);

        foreach (var env in normalized)
        {
            _db.UserEnvironmentAccess.Add(new UserEnvironmentAccess
            {
                UserId = userId,
                Environment = env,
                GrantedByUserId = actorUserId
            });
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = actorUserId,
            UserDisplayName = actorName,
            Action = AuditActions.UserEnvironmentGrantChanged,
            ResourceType = "User",
            ResourceId = userId.ToString(),
            Success = true,
            Result = string.Join(", ", normalized.OrderBy(x => x)),
            Details = "Environment access grants updated"
        }, cancellationToken);
    }

    public async Task BootstrapAdminEnvironmentsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var existing = await _db.UserEnvironmentAccess.AnyAsync(g => g.UserId == userId, cancellationToken);
        if (existing)
        {
            return;
        }

        foreach (var env in AzureEnvironments.All)
        {
            _db.UserEnvironmentAccess.Add(new UserEnvironmentAccess
            {
                UserId = userId,
                Environment = env,
                GrantedByUserId = userId
            });
        }

        await _db.SaveChangesAsync(cancellationToken);
    }
}
