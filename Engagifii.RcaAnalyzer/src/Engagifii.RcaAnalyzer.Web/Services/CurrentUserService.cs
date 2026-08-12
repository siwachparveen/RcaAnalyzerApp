using System.Security.Claims;
using Engagifii.RcaAnalyzer.Persistence.Entities;
using Engagifii.RcaAnalyzer.Persistence.Services;
using Engagifii.RcaAnalyzer.Web.Auth;
using Microsoft.AspNetCore.Components.Authorization;

namespace Engagifii.RcaAnalyzer.Web.Services;

public sealed class CurrentUserService
{
    private readonly AuthenticationStateProvider _authState;
    private readonly IUserDirectory _users;

    public CurrentUserService(AuthenticationStateProvider authState, IUserDirectory users)
    {
        _authState = authState;
        _users = users;
    }

    public async Task<AppUser?> GetAsync(CancellationToken cancellationToken = default)
    {
        var state = await _authState.GetAuthenticationStateAsync();
        var principal = state.User;
        if (principal.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        var idValue = principal.FindFirstValue(ClaimTypesEx.AppUserId);
        if (Guid.TryParse(idValue, out var id))
        {
            return await _users.GetByIdAsync(id, cancellationToken);
        }

        var subject = principal.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? principal.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(subject))
        {
            return null;
        }

        return await _users.GetBySubjectAsync(subject, cancellationToken);
    }

    public async Task<bool> HasPolicyAsync(string policy)
    {
        var user = await GetAsync();
        return user is not null && !user.IsDisabled && AuthPolicies.Can(user.Role, policy);
    }

    public static string Initials(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return "?";
        }

        var parts = displayName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 1)
        {
            return parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant();
        }

        return $"{parts[0][0]}{parts[^1][0]}".ToUpperInvariant();
    }
}
