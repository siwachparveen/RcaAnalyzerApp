using Engagifii.RcaAnalyzer.Domain;
using Engagifii.RcaAnalyzer.Persistence;
using Engagifii.RcaAnalyzer.Persistence.Entities;
using Engagifii.RcaAnalyzer.Persistence.Services;

namespace Engagifii.RcaAnalyzer.Web.Services;

/// <summary>Server-side authorization for analysis targets (role + environment + connection scope).</summary>
public sealed class AnalysisAuthorizationService
{
    private readonly IEnvironmentAccessService _environments;
    private readonly IAzureConnectionStore _connections;
    private readonly IAuditService _audit;

    public AnalysisAuthorizationService(
        IEnvironmentAccessService environments,
        IAzureConnectionStore connections,
        IAuditService audit)
    {
        _environments = environments;
        _connections = connections;
        _audit = audit;
    }

    public async Task EnsureCanAnalyzeAsync(
        AppUser user,
        string environment,
        AnalysisRequest request,
        string? correlationId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(environment))
        {
            throw new InvalidOperationException(
                "Environment not determined. Please select an environment before running analysis.");
        }

        try
        {
            await _environments.EnsureCanAccessSubscriptionAsync(
                user,
                environment,
                request.SubscriptionId,
                cancellationToken);
        }
        catch (UnauthorizedAccessException)
        {
            await _audit.WriteAsync(new AuditWriteRequest
            {
                UserId = user.Id,
                UserDisplayName = user.DisplayName,
                Action = AuditActions.AccessDenied,
                ResourceType = "Analysis",
                Resource = request.TargetResourceIdOrName,
                Environment = environment,
                Success = false,
                Result = "Unauthorized resource/environment",
                CorrelationId = correlationId
            }, cancellationToken);
            throw;
        }
    }

    public async Task<IReadOnlyList<AzureConnection>> ListAccessibleConnectionsAsync(
        AppUser user,
        CancellationToken cancellationToken = default)
    {
        var allowed = await _environments.GetAllowedEnvironmentsAsync(user, cancellationToken);
        var all = await _connections.ListAsync(cancellationToken: cancellationToken);
        if (user.Role == AppRoles.Administrator)
        {
            return all;
        }

        return all.Where(c => allowed.Contains(c.Environment, StringComparer.OrdinalIgnoreCase)).ToList();
    }
}
