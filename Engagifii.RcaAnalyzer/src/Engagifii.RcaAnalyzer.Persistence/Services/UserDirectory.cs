using Engagifii.RcaAnalyzer.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Engagifii.RcaAnalyzer.Persistence.Services;

public interface IUserDirectory
{
    Task<AppUser> UpsertFromClaimsAsync(
        string subjectId,
        string email,
        string displayName,
        string authenticationProvider,
        string? organization = null,
        CancellationToken cancellationToken = default);

    Task<AppUser?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<AppUser?> GetBySubjectAsync(string subjectId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AppUser>> ListAsync(CancellationToken cancellationToken = default);
    Task SetRoleAsync(Guid userId, string role, Guid? actorUserId, string? actorName, CancellationToken cancellationToken = default);
    Task SetDisabledAsync(Guid userId, bool disabled, Guid? actorUserId, string? actorName, CancellationToken cancellationToken = default);
    Task TouchLoginAsync(Guid userId, CancellationToken cancellationToken = default);
}

public sealed class UserDirectory : IUserDirectory
{
    private readonly RcaDbContext _db;
    private readonly IAuditService _audit;

    public UserDirectory(RcaDbContext db, IAuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    public async Task<AppUser> UpsertFromClaimsAsync(
        string subjectId,
        string email,
        string displayName,
        string authenticationProvider,
        string? organization = null,
        CancellationToken cancellationToken = default)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.ExternalSubjectId == subjectId, cancellationToken);
        if (user is null)
        {
            var isFirstUser = !await _db.Users.AnyAsync(cancellationToken);
            user = new AppUser
            {
                ExternalSubjectId = subjectId,
                Email = email,
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? email : displayName,
                AuthenticationProvider = authenticationProvider,
                Organization = organization,
                Role = isFirstUser ? AppRoles.Administrator : AppRoles.Viewer,
                LastLoginAtUtc = DateTimeOffset.UtcNow
            };
            _db.Users.Add(user);
            await _db.SaveChangesAsync(cancellationToken);
            return user;
        }

        user.Email = email;
        user.DisplayName = string.IsNullOrWhiteSpace(displayName) ? user.DisplayName : displayName;
        user.AuthenticationProvider = authenticationProvider;
        if (!string.IsNullOrWhiteSpace(organization))
        {
            user.Organization = organization;
        }

        user.LastLoginAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        return user;
    }

    public Task<AppUser?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, cancellationToken);

    public Task<AppUser?> GetBySubjectAsync(string subjectId, CancellationToken cancellationToken = default) =>
        _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.ExternalSubjectId == subjectId, cancellationToken);

    public async Task<IReadOnlyList<AppUser>> ListAsync(CancellationToken cancellationToken = default) =>
        await _db.Users.AsNoTracking().OrderBy(u => u.DisplayName).ToListAsync(cancellationToken);

    public async Task SetRoleAsync(Guid userId, string role, Guid? actorUserId, string? actorName, CancellationToken cancellationToken = default)
    {
        if (!AppRoles.IsValid(role))
        {
            throw new InvalidOperationException($"Unknown role '{role}'.");
        }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken)
            ?? throw new InvalidOperationException("User not found.");

        var previous = user.Role;
        user.Role = AppRoles.Normalize(role);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = actorUserId,
            UserDisplayName = actorName,
            Action = AuditActions.UserRoleChanged,
            Resource = user.Email,
            ResourceId = user.Id.ToString(),
            Success = true,
            Result = $"{previous} → {user.Role}",
            Details = $"Role changed for {user.DisplayName}"
        }, cancellationToken);
    }

    public async Task SetDisabledAsync(Guid userId, bool disabled, Guid? actorUserId, string? actorName, CancellationToken cancellationToken = default)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken)
            ?? throw new InvalidOperationException("User not found.");

        user.IsDisabled = disabled;
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = actorUserId,
            UserDisplayName = actorName,
            Action = disabled ? AuditActions.UserDisabled : AuditActions.UserEnabled,
            Resource = user.Email,
            ResourceId = user.Id.ToString(),
            Success = true,
            Result = disabled ? "Disabled" : "Enabled"
        }, cancellationToken);
    }

    public async Task TouchLoginAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return;
        }

        user.LastLoginAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
    }
}
