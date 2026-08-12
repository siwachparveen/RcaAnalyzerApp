using Engagifii.RcaAnalyzer.Domain;
using Engagifii.RcaAnalyzer.Persistence;
using Engagifii.RcaAnalyzer.Persistence.Entities;
using Engagifii.RcaAnalyzer.Persistence.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Engagifii.RcaAnalyzer.Tests;

public sealed class EnterpriseFoundationTests
{
    [Fact]
    public async Task First_user_becomes_administrator_and_audit_records_role_change()
    {
        await using var db = CreateDb();
        var audit = new AuditService(db);
        var users = new UserDirectory(db, audit);

        var admin = await users.UpsertFromClaimsAsync("sub-1", "admin@test.local", "Admin User", "Development");
        Assert.Equal(AppRoles.Administrator, admin.Role);

        var viewer = await users.UpsertFromClaimsAsync("sub-2", "viewer@test.local", "Viewer User", "Development");
        Assert.Equal(AppRoles.Viewer, viewer.Role);

        await users.SetRoleAsync(viewer.Id, AppRoles.Engineer, admin.Id, admin.DisplayName);
        var updated = await users.GetByIdAsync(viewer.Id);
        Assert.Equal(AppRoles.Engineer, updated!.Role);

        var logs = await audit.QueryAsync(new AuditQuery { Action = AuditActions.UserRoleChanged });
        Assert.Single(logs);
    }

    [Fact]
    public async Task Analysis_history_persists_and_saved_report_updates_in_place()
    {
        await using var db = CreateDb();
        var audit = new AuditService(db);
        var users = new UserDirectory(db, audit);
        var history = new AnalysisHistoryService(db, audit);
        var reports = new SavedReportService(db, audit);

        var user = await users.UpsertFromClaimsAsync("sub-a", "eng@test.local", "Engineer", "Development");
        var request = new AnalysisRequest
        {
            SubscriptionId = Guid.NewGuid().ToString(),
            TargetKind = TargetKind.AppServicePlan,
            TargetResourceIdOrName = "asp-engagifii-production-auth",
            StartUtc = DateTimeOffset.UtcNow.AddMinutes(-10),
            EndUtc = DateTimeOffset.UtcNow,
            DisplayTimeZone = DisplayTimeZone.Ist
        };

        var run = await history.StartAsync(new StartAnalysisRequest
        {
            UserId = user.Id,
            UserDisplayName = user.DisplayName,
            AnalysisRequest = request,
            ResourceName = "asp-engagifii-production-auth",
            ResourceType = "AppServicePlan",
            Environment = AzureEnvironments.Production
        });

        var report = new RcaReport
        {
            GeneratedAtUtc = DateTimeOffset.UtcNow.ToString("O"),
            Request = request,
            Target = new ResolvedTarget
            {
                RequestedKind = TargetKind.AppServicePlan,
                SubscriptionId = request.SubscriptionId,
                ResourceGroup = "rg",
                PlanName = "asp-engagifii-production-auth"
            },
            ExecutiveSummary = "Test summary",
            FinalConclusion = "GetAllRoles primary contributor"
        };

        await history.CompleteAsync(run.Id, report, "High Confidence");

        var saved = await reports.SaveAsync(new SaveReportRequest
        {
            AnalysisRunId = run.Id,
            CreatedByUserId = user.Id,
            CreatedByUserName = user.DisplayName,
            Title = "Auth spike",
            Tags = ["CPU", "Production"]
        });

        var again = await reports.SaveAsync(new SaveReportRequest
        {
            AnalysisRunId = run.Id,
            CreatedByUserId = user.Id,
            CreatedByUserName = user.DisplayName,
            Title = "Auth spike updated",
            Tags = ["CPU", "Authentication"]
        });

        Assert.Equal(saved.Id, again.Id);
        Assert.Equal("Auth spike updated", again.Title);

        var listed = await history.QueryAsync(new AnalysisHistoryQuery { Search = "auth" });
        Assert.Single(listed);
        Assert.Equal(AnalysisRunStatus.Completed, listed[0].Status);
    }

    [Fact]
    public void Auth_policies_respect_role_rank()
    {
        Assert.True(Web.Auth.AuthPolicies.Can(AppRoles.Administrator, Web.Auth.AuthPolicies.CanManageUsers));
        Assert.False(Web.Auth.AuthPolicies.Can(AppRoles.Engineer, Web.Auth.AuthPolicies.CanManageUsers));
        Assert.True(Web.Auth.AuthPolicies.Can(AppRoles.Engineer, Web.Auth.AuthPolicies.CanRunAnalysis));
        Assert.False(Web.Auth.AuthPolicies.Can(AppRoles.Viewer, Web.Auth.AuthPolicies.CanRunAnalysis));
        Assert.True(Web.Auth.AuthPolicies.Can(AppRoles.Viewer, Web.Auth.AuthPolicies.Authenticated));
    }

    private static RcaDbContext CreateDb()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<RcaDbContext>()
            .UseSqlite(connection)
            .Options;
        var db = new RcaDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }
}
