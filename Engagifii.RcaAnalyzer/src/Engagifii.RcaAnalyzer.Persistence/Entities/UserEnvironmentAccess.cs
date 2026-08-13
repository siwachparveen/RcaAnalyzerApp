namespace Engagifii.RcaAnalyzer.Persistence.Entities;

/// <summary>
/// Grants a user access to an Azure environment (Production, QA, etc.).
/// Administrators implicitly have all environments.
/// </summary>
public sealed class UserEnvironmentAccess
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public AppUser? User { get; set; }
    public string Environment { get; set; } = AzureEnvironments.Production;
    public DateTimeOffset GrantedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public Guid? GrantedByUserId { get; set; }
}
