using Engagifii.RcaAnalyzer.Domain;
using Engagifii.RcaAnalyzer.Persistence;
using Engagifii.RcaAnalyzer.Persistence.Entities;
using Engagifii.RcaAnalyzer.Persistence.Services;
using Engagifii.RcaAnalyzer.Web.Auth;
using Engagifii.RcaAnalyzer.Web.Configuration;
using Engagifii.RcaAnalyzer.Web.Startup;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Engagifii.RcaAnalyzer.Tests;

public sealed class ProductionHardeningTests
{
    [Fact]
    public void Production_with_Development_auth_fails_validation()
    {
        var env = new FakeHostEnvironment { EnvironmentName = Environments.Production };
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Mode"] = "Development",
            ["Database:Provider"] = "SqlServer",
            ["Database:ConnectionString"] = "Server=tcp:example;Database=rca;",
            ["Database:ApplyMigrationsOnStartup"] = "false",
            ["DataProtection:KeysPath"] = "/keys"
        }).Build();

        var errors = ProductionConfigurationValidator.Validate(env, config);
        Assert.Contains(errors, e => e.Contains("EntraId", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Production_with_Entra_and_SqlServer_passes_when_complete()
    {
        var env = new FakeHostEnvironment { EnvironmentName = Environments.Production };
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Mode"] = "EntraId",
            ["AzureAd:TenantId"] = "11111111-1111-1111-1111-111111111111",
            ["AzureAd:ClientId"] = "22222222-2222-2222-2222-222222222222",
            ["AzureAd:Instance"] = "https://login.microsoftonline.com/",
            ["Database:Provider"] = "SqlServer",
            ["Database:ConnectionString"] = "Server=tcp:example;Database=rca;",
            ["Database:ApplyMigrationsOnStartup"] = "false",
            ["DataProtection:KeysPath"] = "/persistent/keys"
        }).Build();

        Assert.Empty(ProductionConfigurationValidator.Validate(env, config));
    }

    [Fact]
    public void Development_auth_requires_explicit_mode()
    {
        var env = new FakeHostEnvironment { EnvironmentName = Environments.Development };
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Database:Provider"] = "Sqlite"
        }).Build();

        var errors = ProductionConfigurationValidator.Validate(env, config);
        Assert.Contains(errors, e => e.Contains("Authentication:Mode", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Audit_records_are_append_only()
    {
        await using var db = CreateDb();
        var audit = new AuditService(db);
        await audit.WriteAsync(new AuditWriteRequest { Action = AuditActions.Login, Success = true });
        var entry = await db.AuditLogs.SingleAsync();
        entry.Details = "tamper";
        db.AuditLogs.Update(entry);
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public void Audit_scrubber_redacts_secrets()
    {
        var scrubbed = AuditSecretScrubber.Scrub("client_secret=super-secret-value Bearer abc.def.ghi");
        Assert.DoesNotContain("super-secret-value", scrubbed);
        Assert.Contains("[REDACTED]", scrubbed);
    }

    [Fact]
    public async Task Environment_access_blocks_unauthorized_environment()
    {
        await using var db = CreateDb();
        var audit = new AuditService(db);
        var users = new UserDirectory(db, audit);
        var access = new EnvironmentAccessService(db, audit);

        var admin = await users.UpsertFromClaimsAsync("a1", "a@test.local", "Admin", "Development");
        var engineer = await users.UpsertFromClaimsAsync("e1", "e@test.local", "Eng", "Development");
        await users.SetRoleAsync(engineer.Id, AppRoles.Engineer, admin.Id, admin.DisplayName);
        await access.SetUserEnvironmentsAsync(engineer.Id, [AzureEnvironments.Qa], admin.Id, admin.DisplayName);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            access.EnsureCanAccessEnvironmentAsync(engineer, AzureEnvironments.Production));
    }

    [Fact]
    public void Rbac_policies_deny_viewer_admin_actions()
    {
        Assert.False(AuthPolicies.Can(AppRoles.Viewer, AuthPolicies.CanManageUsers));
        Assert.False(AuthPolicies.Can(AppRoles.Engineer, AuthPolicies.CanManageAzureConnections));
        Assert.True(AuthPolicies.Can(AppRoles.Viewer, AuthPolicies.Authenticated));
    }

    [Fact]
    public void Analysis_environment_must_be_explicit()
    {
        var request = new StartAnalysisRequest
        {
            UserId = Guid.NewGuid(),
            UserDisplayName = "x",
            AnalysisRequest = new AnalysisRequest
            {
                SubscriptionId = "sub",
                TargetKind = TargetKind.AppServicePlan,
                TargetResourceIdOrName = "plan",
                StartUtc = DateTimeOffset.UtcNow.AddMinutes(-5),
                EndUtc = DateTimeOffset.UtcNow,
                DisplayTimeZone = DisplayTimeZone.Utc
            },
            ResourceName = "plan",
            ResourceType = "AppServicePlan"
        };

        Assert.True(string.IsNullOrWhiteSpace(request.Environment));
    }

    private static RcaDbContext CreateDb()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<RcaDbContext>()
            .UseSqlite(connection)
            .AddInterceptors(new AppendOnlyAuditInterceptor())
            .Options;
        var db = new RcaDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    private sealed class FakeHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Test";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
