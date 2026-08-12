using Azure.Core;
using Azure.Identity;
using Azure.ResourceManager;
using Engagifii.RcaAnalyzer.Persistence.Entities;
using Engagifii.RcaAnalyzer.Persistence.Services;
using Microsoft.AspNetCore.DataProtection;

namespace Engagifii.RcaAnalyzer.Web.Services;

public sealed class AzureConnectionManager
{
    private const string ProtectorPurpose = "Engagifii.RcaAnalyzer.AzureConnection.ClientSecret.v1";
    private readonly IAzureConnectionStore _store;
    private readonly IAuditService _audit;
    private readonly IDataProtector _protector;
    private readonly ILogger<AzureConnectionManager> _logger;

    public AzureConnectionManager(
        IAzureConnectionStore store,
        IAuditService audit,
        IDataProtectionProvider dataProtection,
        ILogger<AzureConnectionManager> logger)
    {
        _store = store;
        _audit = audit;
        _protector = dataProtection.CreateProtector(ProtectorPurpose);
        _logger = logger;
    }

    public Task<IReadOnlyList<AzureConnection>> ListAsync(CancellationToken cancellationToken = default) =>
        _store.ListAsync(cancellationToken: cancellationToken);

    public Task<AzureConnection?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        _store.GetAsync(id, cancellationToken);

    public async Task<AzureConnection> CreateAsync(AzureConnectionUpsert request, CancellationToken cancellationToken = default)
    {
        Validate(request);
        var entity = new AzureConnection
        {
            Name = request.Name.Trim(),
            Environment = request.Environment.Trim(),
            TenantId = request.TenantId.Trim(),
            SubscriptionId = request.SubscriptionId.Trim(),
            SubscriptionDisplayName = request.SubscriptionDisplayName?.Trim(),
            DefaultResourceGroup = request.DefaultResourceGroup?.Trim(),
            AuthMode = request.AuthMode,
            ClientId = NullIfEmpty(request.ClientId),
            KeyVaultSecretUri = NullIfEmpty(request.KeyVaultSecretUri),
            CreatedByUserId = request.ActorUserId,
            Status = AzureConnectionStatus.NotConfigured,
            LastValidationMessage = "Not validated yet"
        };

        if (!string.IsNullOrWhiteSpace(request.ClientSecret))
        {
            entity.ClientSecretProtected = _protector.Protect(request.ClientSecret.Trim());
        }

        await _store.AddAsync(entity, cancellationToken);
        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = request.ActorUserId,
            UserDisplayName = request.ActorUserName,
            Action = AuditActions.AzureConnectionCreated,
            Resource = entity.Name,
            ResourceId = entity.Id.ToString(),
            Environment = entity.Environment,
            Success = true
        }, cancellationToken);
        return entity;
    }

    public async Task<AzureConnection> UpdateAsync(Guid id, AzureConnectionUpsert request, CancellationToken cancellationToken = default)
    {
        Validate(request);
        var entity = await _store.GetTrackedAsync(id, cancellationToken)
            ?? throw new InvalidOperationException("Azure connection not found.");

        entity.Name = request.Name.Trim();
        entity.Environment = request.Environment.Trim();
        entity.TenantId = request.TenantId.Trim();
        entity.SubscriptionId = request.SubscriptionId.Trim();
        entity.SubscriptionDisplayName = request.SubscriptionDisplayName?.Trim();
        entity.DefaultResourceGroup = request.DefaultResourceGroup?.Trim();
        entity.AuthMode = request.AuthMode;
        entity.ClientId = NullIfEmpty(request.ClientId);
        entity.KeyVaultSecretUri = NullIfEmpty(request.KeyVaultSecretUri);
        if (!string.IsNullOrWhiteSpace(request.ClientSecret))
        {
            entity.ClientSecretProtected = _protector.Protect(request.ClientSecret.Trim());
        }

        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        entity.Status = AzureConnectionStatus.NotConfigured;
        entity.LastValidationMessage = "Pending validation";
        await _store.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = request.ActorUserId,
            UserDisplayName = request.ActorUserName,
            Action = AuditActions.AzureConnectionModified,
            Resource = entity.Name,
            ResourceId = entity.Id.ToString(),
            Environment = entity.Environment,
            Success = true
        }, cancellationToken);
        return entity;
    }

    public async Task ArchiveAsync(Guid id, Guid actorUserId, string actorName, CancellationToken cancellationToken = default)
    {
        var entity = await _store.GetTrackedAsync(id, cancellationToken)
            ?? throw new InvalidOperationException("Azure connection not found.");
        entity.IsArchived = true;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _store.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = actorUserId,
            UserDisplayName = actorName,
            Action = AuditActions.AzureConnectionDeleted,
            Resource = entity.Name,
            ResourceId = entity.Id.ToString(),
            Environment = entity.Environment,
            Success = true,
            Result = "Archived"
        }, cancellationToken);
    }

    public async Task<AzureConnectionTestResult> TestAsync(Guid id, Guid actorUserId, string actorName, CancellationToken cancellationToken = default)
    {
        var entity = await _store.GetTrackedAsync(id, cancellationToken)
            ?? throw new InvalidOperationException("Azure connection not found.");

        AzureConnectionTestResult result;
        try
        {
            var credential = CreateCredential(entity);
            var arm = new ArmClient(credential, entity.SubscriptionId);
            var sub = await arm.GetSubscriptionResource(
                new ResourceIdentifier($"/subscriptions/{entity.SubscriptionId}")).GetAsync(cancellationToken);
            var display = sub.Value.Data.DisplayName;
            entity.SubscriptionDisplayName ??= display;
            entity.Status = AzureConnectionStatus.Connected;
            entity.LastValidationMessage = $"Connected to subscription '{display}'.";
            entity.LastValidatedAtUtc = DateTimeOffset.UtcNow;
            entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
            result = new AzureConnectionTestResult(AzureConnectionStatus.Connected, entity.LastValidationMessage);
        }
        catch (AuthenticationFailedException ex)
        {
            _logger.LogWarning(ex, "Azure connection auth failed for {ConnectionId}", id);
            result = Fail(entity, AzureConnectionStatus.AuthenticationFailed,
                "Authentication failed. Check Managed Identity / Entra credentials.");
        }
        catch (global::Azure.RequestFailedException ex) when (ex.Status is 401 or 403)
        {
            _logger.LogWarning(ex, "Azure connection permission denied for {ConnectionId}", id);
            result = Fail(entity, AzureConnectionStatus.PermissionDenied,
                "Permission denied. Grant Reader on the subscription/resource group.");
        }
        catch (global::Azure.RequestFailedException ex)
        {
            _logger.LogWarning(ex, "Azure connection resource unavailable for {ConnectionId}", id);
            result = Fail(entity, AzureConnectionStatus.ResourceUnavailable,
                $"Resource unavailable (HTTP {ex.Status}).");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Azure connection test failed for {ConnectionId}", id);
            result = Fail(entity, AzureConnectionStatus.ResourceUnavailable,
                "Connection test failed. See server logs for details.");
        }

        await _store.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync(new AuditWriteRequest
        {
            UserId = actorUserId,
            UserDisplayName = actorName,
            Action = AuditActions.AzureConnectionTested,
            Resource = entity.Name,
            ResourceId = entity.Id.ToString(),
            Environment = entity.Environment,
            Success = result.Status == AzureConnectionStatus.Connected,
            Result = result.Status.ToString(),
            Details = result.Message
        }, cancellationToken);

        return result;
    }

    public TokenCredential CreateCredential(AzureConnection connection) =>
        connection.AuthMode switch
        {
            AzureAuthMode.ManagedIdentity => CreateManagedIdentityCredential(connection.ClientId),
            AzureAuthMode.ServicePrincipal => CreateServicePrincipalCredential(connection),
            _ => new DefaultAzureCredential()
        };

    private static TokenCredential CreateManagedIdentityCredential(string? clientId) =>
        string.IsNullOrWhiteSpace(clientId)
            ? new ManagedIdentityCredential(new ManagedIdentityCredentialOptions())
            : new ManagedIdentityCredential(
                new ManagedIdentityCredentialOptions(ManagedIdentityId.FromUserAssignedClientId(clientId)));

    private TokenCredential CreateServicePrincipalCredential(AzureConnection connection)
    {
        if (string.IsNullOrWhiteSpace(connection.ClientId) || string.IsNullOrWhiteSpace(connection.TenantId))
        {
            throw new InvalidOperationException("Service principal connections require Tenant ID and Client ID.");
        }

        if (string.IsNullOrWhiteSpace(connection.ClientSecretProtected))
        {
            throw new InvalidOperationException(
                "No protected client secret is available. Prefer Managed Identity / DefaultAzureCredential, or re-enter the secret.");
        }

        string secret;
        try
        {
            secret = _protector.Unprotect(connection.ClientSecretProtected);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to unprotect client secret for connection {ConnectionId}", connection.Id);
            throw new InvalidOperationException("Stored client secret could not be decrypted.");
        }

        return new ClientSecretCredential(connection.TenantId, connection.ClientId, secret);
    }

    private static AzureConnectionTestResult Fail(AzureConnection entity, AzureConnectionStatus status, string message)
    {
        entity.Status = status;
        entity.LastValidationMessage = message;
        entity.LastValidatedAtUtc = DateTimeOffset.UtcNow;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        return new AzureConnectionTestResult(status, message);
    }

    private static void Validate(AzureConnectionUpsert request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            throw new InvalidOperationException("Connection name is required.");
        }

        if (string.IsNullOrWhiteSpace(request.TenantId) || string.IsNullOrWhiteSpace(request.SubscriptionId))
        {
            throw new InvalidOperationException("Tenant ID and Subscription ID are required.");
        }

        if (!AzureEnvironments.All.Contains(request.Environment, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Environment must be one of: {string.Join(", ", AzureEnvironments.All)}");
        }
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record AzureConnectionUpsert(
    string Name,
    string Environment,
    string TenantId,
    string SubscriptionId,
    string? SubscriptionDisplayName,
    string? DefaultResourceGroup,
    AzureAuthMode AuthMode,
    string? ClientId,
    string? ClientSecret,
    string? KeyVaultSecretUri,
    Guid ActorUserId,
    string ActorUserName);

public sealed record AzureConnectionTestResult(AzureConnectionStatus Status, string Message);
