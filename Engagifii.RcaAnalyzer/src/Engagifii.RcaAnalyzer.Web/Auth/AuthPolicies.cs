using Engagifii.RcaAnalyzer.Persistence.Entities;

namespace Engagifii.RcaAnalyzer.Web.Auth;

public static class AuthPolicies
{
    public const string Authenticated = "Authenticated";
    public const string CanRunAnalysis = "CanRunAnalysis";
    public const string CanSaveReports = "CanSaveReports";
    public const string CanManageAzureConnections = "CanManageAzureConnections";
    public const string CanViewAudit = "CanViewAudit";
    public const string CanManageUsers = "CanManageUsers";
    public const string CanExport = "CanExport";

    public static bool RoleAtLeast(string? role, string minimum) =>
        Rank(role) >= Rank(minimum);

    public static bool Can(string? role, string policy) => policy switch
    {
        CanRunAnalysis => RoleAtLeast(role, AppRoles.Engineer),
        CanSaveReports => RoleAtLeast(role, AppRoles.Engineer),
        CanExport => RoleAtLeast(role, AppRoles.Engineer),
        CanManageAzureConnections => RoleAtLeast(role, AppRoles.Administrator),
        CanViewAudit => RoleAtLeast(role, AppRoles.Administrator),
        CanManageUsers => RoleAtLeast(role, AppRoles.Administrator),
        Authenticated => !string.IsNullOrWhiteSpace(role),
        _ => false
    };

    private static int Rank(string? role) => role switch
    {
        AppRoles.Administrator => 3,
        AppRoles.Engineer => 2,
        AppRoles.Viewer => 1,
        _ => 0
    };
}

public static class ClaimTypesEx
{
    public const string AppUserId = "rca_user_id";
    public const string AppRole = "rca_role";
}
