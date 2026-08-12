namespace Engagifii.RcaAnalyzer.Persistence.Entities;

public sealed class AzureConnection
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Environment { get; set; } = AzureEnvironments.Production;
    public string TenantId { get; set; } = string.Empty;
    public string SubscriptionId { get; set; } = string.Empty;
    public string? SubscriptionDisplayName { get; set; }
    public string? DefaultResourceGroup { get; set; }
    public AzureAuthMode AuthMode { get; set; } = AzureAuthMode.DefaultAzureCredential;
    public string? ClientId { get; set; }

    /// <summary>
    /// Protected secret reference (Data Protection protected payload or Key Vault URI).
    /// Never expose to UI.
    /// </summary>
    public string? ClientSecretProtected { get; set; }

    /// <summary>
    /// Optional Key Vault URI that holds the client secret. Preferred over local secret storage.
    /// </summary>
    public string? KeyVaultSecretUri { get; set; }

    public AzureConnectionStatus Status { get; set; } = AzureConnectionStatus.NotConfigured;
    public string? LastValidationMessage { get; set; }
    public DateTimeOffset? LastValidatedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public bool IsArchived { get; set; }
}

public enum AzureAuthMode
{
    DefaultAzureCredential = 0,
    ManagedIdentity = 1,
    ServicePrincipal = 2
}

public enum AzureConnectionStatus
{
    NotConfigured = 0,
    Connected = 1,
    AuthenticationFailed = 2,
    PermissionDenied = 3,
    ResourceUnavailable = 4
}

public static class AzureEnvironments
{
    public const string Production = "Production";
    public const string PreProduction = "Pre-Production";
    public const string Qa = "QA";
    public const string Development = "Development";

    public static readonly IReadOnlyList<string> All =
        [Production, PreProduction, Qa, Development];
}
