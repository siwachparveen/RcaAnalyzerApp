using System.Text;
using Engagifii.RcaAnalyzer.Domain;
using Engagifii.RcaAnalyzer.Persistence;
using Engagifii.RcaAnalyzer.Persistence.Entities;
using Engagifii.RcaAnalyzer.Persistence.Services;
using Engagifii.RcaAnalyzer.Web.Auth;
using Engagifii.RcaAnalyzer.Web.Services;
using Engagifii.RcaAnalyzer.Web.Startup;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Engagifii.RcaAnalyzer.Tests;

public sealed class ProductionHardeningTests
{
    [Fact]
    public void Production_with_Development_auth_fails_validation()
    {
        var env = new FakeHostEnvironment { EnvironmentName = Environments.Production };
        var config = CompleteProductionConfig(new Dictionary<string, string?>
        {
            ["Authentication:Mode"] = "Development"
        });

        var errors = ProductionConfigurationValidator.Validate(env, config);
        Assert.Contains(errors, e => e.Contains("EntraId", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Production_with_Entra_TenantId_ClientId_only_fails_without_credential()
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
            ["DataProtection:BlobUri"] = "https://storage.blob.core.windows.net/keys/key.xml"
        }).Build();

        var errors = ProductionConfigurationValidator.Validate(env, config);
        Assert.Contains(errors, e => e.Contains("client credential", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Production_with_Entra_and_ClientSecret_passes_when_complete()
    {
        var env = new FakeHostEnvironment { EnvironmentName = Environments.Production };
        var config = CompleteProductionConfig();

        Assert.Empty(ProductionConfigurationValidator.Validate(env, config));
        var report = ProductionConfigurationValidator.BuildReadinessReport(env, config);
        Assert.Equal(ReadinessStatus.Ready, report.OverallStatus);
    }

    [Fact]
    public void Production_KeysPath_only_is_warning_not_ready_for_multi_instance()
    {
        var env = new FakeHostEnvironment { EnvironmentName = Environments.Production };
        var config = CompleteProductionConfig(new Dictionary<string, string?>
        {
            ["DataProtection:BlobUri"] = "",
            ["DataProtection:KeysPath"] = "/persistent/keys"
        });

        Assert.Empty(ProductionConfigurationValidator.Validate(env, config));
        var report = ProductionConfigurationValidator.BuildReadinessReport(env, config);
        Assert.Equal(ReadinessStatus.Warning, report.OverallStatus);
        Assert.Equal(ReadinessStatus.Warning, report.DataProtectionStatus);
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
    public async Task Audit_update_is_rejected()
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
    public async Task Audit_delete_is_rejected()
    {
        await using var db = CreateDb();
        var audit = new AuditService(db);
        await audit.WriteAsync(new AuditWriteRequest { Action = AuditActions.Login, Success = true });
        var entry = await db.AuditLogs.SingleAsync();
        db.AuditLogs.Remove(entry);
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
    public async Task Audit_write_scrubs_secrets_from_details()
    {
        await using var db = CreateDb();
        var audit = new AuditService(db);
        await audit.WriteAsync(new AuditWriteRequest
        {
            Action = AuditActions.AzureConnectionCreated,
            Success = true,
            Details = "ClientSecret=VerySecretValue123 Password=dbpass",
            CorrelationId = "RCA-20260101-000001",
            ResourceType = "AzureConnection",
            UserAgent = "TestAgent/1.0"
        });

        var entry = await db.AuditLogs.SingleAsync();
        Assert.DoesNotContain("VerySecretValue123", entry.Details);
        Assert.DoesNotContain("dbpass", entry.Details);
        Assert.Equal("AzureConnection", entry.ResourceType);
        Assert.Equal("RCA-20260101-000001", entry.CorrelationId);
        Assert.Equal("TestAgent/1.0", entry.UserAgent);
    }

    [Fact]
    public async Task Unauthorized_environment_returns_access_denied_before_orchestrator()
    {
        await using var db = CreateDb();
        var audit = new AuditService(db);
        var users = new UserDirectory(db, audit);
        var access = new EnvironmentAccessService(db, audit);
        var connections = new AzureConnectionStore(db);
        var authz = new AnalysisAuthorizationService(access, connections, audit);
        var orchestratorInvoked = false;

        var admin = await users.UpsertFromClaimsAsync("a1", "a@test.local", "Admin", "Development");
        var engineer = await users.UpsertFromClaimsAsync("e1", "e@test.local", "Eng", "Development");
        await users.SetRoleAsync(engineer.Id, AppRoles.Engineer, admin.Id, admin.DisplayName);
        await access.SetUserEnvironmentsAsync(engineer.Id, [AzureEnvironments.Qa], admin.Id, admin.DisplayName);

        var request = new AnalysisRequest
        {
            SubscriptionId = "sub-1",
            TargetKind = TargetKind.AppServicePlan,
            TargetResourceIdOrName = "plan",
            StartUtc = DateTimeOffset.UtcNow.AddMinutes(-5),
            EndUtc = DateTimeOffset.UtcNow,
            DisplayTimeZone = DisplayTimeZone.Utc
        };

        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
        {
            await authz.EnsureCanAnalyzeAsync(engineer, AzureEnvironments.Production, request, "RCA-TEST-1");
            orchestratorInvoked = true; // mirrors ReportPage: AnalyzeAsync only after EnsureCanAnalyzeAsync
        });

        Assert.False(orchestratorInvoked);
        Assert.Contains(await db.AuditLogs.ToListAsync(), a => a.Action == AuditActions.AccessDenied);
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

    [Fact]
    public async Task Health_response_writer_does_not_leak_secrets_or_exceptions()
    {
        var report = new HealthReport(
            new Dictionary<string, HealthReportEntry>
            {
                ["database"] = new HealthReportEntry(
                    HealthStatus.Unhealthy,
                    description: "Server=tcp:secret.database.windows.net;Password=SuperSecret!",
                    duration: TimeSpan.FromMilliseconds(1),
                    exception: new InvalidOperationException("Connection string Password=SuperSecret! failed"),
                    data: null)
            },
            TimeSpan.FromMilliseconds(1));

        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        await SafeHealthChecks.WriteSafeAsync(context, report);
        context.Response.Body.Position = 0;
        var body = await new StreamReader(context.Response.Body, Encoding.UTF8).ReadToEndAsync();

        Assert.Contains("Unhealthy", body);
        Assert.DoesNotContain("SuperSecret", body);
        Assert.DoesNotContain("Password=", body);
        Assert.DoesNotContain("Connection string", body);
        Assert.DoesNotContain("exception", body, StringComparison.OrdinalIgnoreCase);
    }

    private static IConfiguration CompleteProductionConfig(Dictionary<string, string?>? overrides = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["Authentication:Mode"] = "EntraId",
            ["AzureAd:TenantId"] = "11111111-1111-1111-1111-111111111111",
            ["AzureAd:ClientId"] = "22222222-2222-2222-2222-222222222222",
            ["AzureAd:ClientSecret"] = "not-a-real-secret-for-tests",
            ["AzureAd:Instance"] = "https://login.microsoftonline.com/",
            ["Database:Provider"] = "SqlServer",
            ["Database:ConnectionString"] = "Server=tcp:example;Database=rca;",
            ["Database:ApplyMigrationsOnStartup"] = "false",
            ["DataProtection:BlobUri"] = "https://storage.blob.core.windows.net/keys/key.xml",
            ["DataProtection:KeysPath"] = ""
        };

        if (overrides is not null)
        {
            foreach (var kv in overrides)
            {
                values[kv.Key] = kv.Value;
            }
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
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
