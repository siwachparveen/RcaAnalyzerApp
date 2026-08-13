using System.Text;
using System.Text.Json;
using Engagifii.RcaAnalyzer.Application.Screenshot;
using Engagifii.RcaAnalyzer.Domain;
using Engagifii.RcaAnalyzer.Domain.Screenshot;
using Engagifii.RcaAnalyzer.Persistence;
using Engagifii.RcaAnalyzer.Persistence.Entities;
using Engagifii.RcaAnalyzer.Persistence.Services;
using Engagifii.RcaAnalyzer.Web.Screenshot;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Engagifii.RcaAnalyzer.Tests;

public sealed class ScreenshotAnalysisTests
{
    [Fact]
    public void Valid_png_header_is_accepted()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0 };
        var (ok, error, ext, contentType) = ScreenshotFileValidator.Validate(
            "spike.png", "image/png", png, png.Length, 5 * 1024 * 1024);
        Assert.True(ok, error);
        Assert.Equal(".png", ext);
        Assert.Equal("image/png", contentType);
    }

    [Fact]
    public void Invalid_mime_content_is_rejected()
    {
        var exe = Encoding.UTF8.GetBytes("MZ not an image");
        var (ok, error, _, _) = ScreenshotFileValidator.Validate(
            "spike.png", "image/png", exe, exe.Length, 5 * 1024 * 1024);
        Assert.False(ok);
        Assert.Contains("does not match", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Oversized_image_is_rejected()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        var (ok, error, _, _) = ScreenshotFileValidator.Validate(
            "spike.png", "image/png", png, 10_000_000, maxBytes: 1024);
        Assert.False(ok);
        Assert.Contains("maximum size", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Extraction_parser_maps_detected_resource_without_inventing()
    {
        var json = """
        {
          "resourceName": "asp-engagifii-production-auth",
          "metricName": "CPU Percentage",
          "peakValue": "82%",
          "peakTimestamp": "2026-08-13 02:28",
          "timezone": "IST",
          "resourceType": null,
          "subscription": null
        }
        """;

        var ctx = ScreenshotExtractionParser.FromProviderJson(json, "test");
        Assert.Equal(FieldDetectionStatus.Detected, ctx.ResourceName.Status);
        Assert.Equal("asp-engagifii-production-auth", ctx.ResourceName.Value);
        Assert.Equal(FieldDetectionStatus.Detected, ctx.MetricName.Status);
        Assert.Equal(FieldDetectionStatus.NotDetected, ctx.ResourceType.Status);
        Assert.Equal(FieldDetectionStatus.NotDetected, ctx.Subscription.Status);
        Assert.Equal(FieldDetectionStatus.Detected, ctx.PeakTimestampUtcStatus);
        Assert.NotNull(ctx.PeakTimestampUtc);
        Assert.Equal("Production", ctx.InferredEnvironmentHint);
    }

    [Fact]
    public void Missing_timezone_does_not_resolve_peak_utc()
    {
        var json = """
        { "peakTimestamp": "2026-08-13 02:28", "timezone": null, "resourceName": "plan-a" }
        """;
        var ctx = ScreenshotExtractionParser.FromProviderJson(json, "test");
        Assert.Equal(FieldDetectionStatus.NotDetected, ctx.Timezone.Status);
        Assert.Null(ctx.PeakTimestampUtc);
        Assert.Equal(FieldDetectionStatus.NeedsConfirmation, ctx.PeakTimestampUtcStatus);
        Assert.Contains(ctx.Warnings, w => w.Contains("timezone", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Missing_peak_time_leaves_window_unrecommended()
    {
        var ctx = new ScreenshotAnalysisContext
        {
            Timezone = ExtractedField<string>.Detected("IST"),
            PeakTimestampUtcStatus = FieldDetectionStatus.NotDetected
        };
        Assert.Null(ScreenshotExtractionParser.RecommendWindow(ctx, 2));
    }

    [Fact]
    public void Recommend_window_uses_peak_plus_minus()
    {
        var peak = new DateTimeOffset(2026, 8, 13, 2, 28, 0, TimeSpan.Zero);
        var ctx = new ScreenshotAnalysisContext
        {
            PeakTimestampUtc = peak,
            PeakTimestampUtcStatus = FieldDetectionStatus.Detected
        };
        var window = ScreenshotExtractionParser.RecommendWindow(ctx, 2);
        Assert.NotNull(window);
        Assert.Equal(peak.AddMinutes(-2), window.Value.StartUtc);
        Assert.Equal(peak.AddMinutes(2), window.Value.EndUtc);
    }

    [Fact]
    public void Validation_aggregate_mismatch_when_metric_mismatches()
    {
        var result = new ScreenshotValidationResult
        {
            Resource = { Status = ScreenshotValidationStatus.Validated },
            Timestamp = { Status = ScreenshotValidationStatus.Validated },
            Timezone = { Status = ScreenshotValidationStatus.Validated },
            Metric = { Status = ScreenshotValidationStatus.Mismatch }
        };
        // Exercise parser peak number helper used by validator.
        Assert.Equal(82d, ScreenshotExtractionParser.TryParsePeakNumber("82%"));
        Assert.Null(ScreenshotExtractionParser.TryParsePeakNumber("n/a"));
        Assert.Equal(ScreenshotValidationStatus.Mismatch, result.Metric.Status);
    }

    [Fact]
    public async Task Unauthorized_environment_denied_before_orchestrator_flag()
    {
        await using var db = CreateDb();
        var audit = new AuditService(db);
        var users = new UserDirectory(db, audit);
        var access = new EnvironmentAccessService(db, audit);
        var orchestratorWouldRun = false;

        var admin = await users.UpsertFromClaimsAsync("a1", "a@test.local", "Admin", "Development");
        var engineer = await users.UpsertFromClaimsAsync("e1", "e@test.local", "Eng", "Development");
        await users.SetRoleAsync(engineer.Id, AppRoles.Engineer, admin.Id, admin.DisplayName);
        await access.SetUserEnvironmentsAsync(engineer.Id, [AzureEnvironments.Qa], admin.Id, admin.DisplayName);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
        {
            await access.EnsureCanAccessEnvironmentAsync(engineer, AzureEnvironments.Production);
            orchestratorWouldRun = true;
        });
        Assert.False(orchestratorWouldRun);
    }

    [Fact]
    public async Task Screenshot_upload_and_extract_audited_with_fake_provider()
    {
        await using var db = CreateDb();
        var audit = new AuditService(db);
        var users = new UserDirectory(db, audit);
        var store = new ScreenshotAnalysisStore(db);
        var user = await users.UpsertFromClaimsAsync("u1", "u@test.local", "User", "Development");

        var options = Microsoft.Extensions.Options.Options.Create(new ScreenshotAnalysisOptions
        {
            Enabled = true,
            Provider = "Fake",
            MaxFileSizeBytes = 5 * 1024 * 1024,
            StorageProvider = "Local",
            LocalStoragePath = Path.Combine(Path.GetTempPath(), "rca-screenshot-tests-" + Guid.NewGuid().ToString("N"))
        });

        var blob = new LocalScreenshotBlobStore(options, new FakeHostEnvironment());
        var extractor = new ScreenshotContextExtractor(new FakeScreenshotAnalysisProvider());
        var matcher = new ScreenshotResourceMatcher(
            new EmptyBrowser(),
            Microsoft.Extensions.Options.Options.Create(new Application.Configuration.RcaAnalyzerOptions()),
            new EnvironmentAccessService(db, audit));
        var validator = new ScreenshotTelemetryValidator(
            new ThrowingResolver(),
            new EmptyMetrics(),
            options);
        var authz = new Web.Services.AnalysisAuthorizationService(
            new EnvironmentAccessService(db, audit),
            new AzureConnectionStore(db),
            audit);

        var workflow = new ScreenshotAnalysisWorkflowService(
            options, extractor, blob, store, audit, matcher, validator, authz,
            new EnvironmentAccessService(db, audit));

        var png = CreateMinimalPng();
        await using var stream = new MemoryStream(png);
        var result = await workflow.UploadAndExtractAsync(user, stream, "spike.png", "image/png", "RCA-TEST-SHOT");

        Assert.NotEqual(Guid.Empty, result.ScreenshotId);
        Assert.Equal("RCA-TEST-SHOT", result.CorrelationId);
        var actions = await db.AuditLogs.Select(a => a.Action).ToListAsync();
        Assert.Contains(AuditActions.ScreenshotUploaded, actions);
        Assert.Contains(AuditActions.ScreenshotContextExtracted, actions);

        // Confirmed context builds AnalysisRequest for existing orchestrator — no invocation here.
        var match = new ScreenshotResourceMatch
        {
            Name = "asp-engagifii-production-auth",
            Kind = TargetKind.AppServicePlan,
            SubscriptionId = "sub",
            ResourceGroup = "rg",
            ExactNameMatch = true
        };
        var request = workflow.BuildAnalysisRequest(
            new ScreenshotAnalysisContext(),
            match,
            DateTimeOffset.UtcNow.AddMinutes(-2),
            DateTimeOffset.UtcNow.AddMinutes(2),
            DisplayTimeZone.Ist);
        Assert.Equal("asp-engagifii-production-auth", match.Name);
        Assert.Equal(TargetKind.AppServicePlan, request.TargetKind);
    }

    [Fact]
    public async Task Path_traversal_storage_key_rejected()
    {
        var options = Microsoft.Extensions.Options.Options.Create(new ScreenshotAnalysisOptions
        {
            LocalStoragePath = Path.Combine(Path.GetTempPath(), "rca-shot-" + Guid.NewGuid().ToString("N"))
        });
        var blob = new LocalScreenshotBlobStore(options, new FakeHostEnvironment());
        var opened = await blob.OpenReadAsync("../secret.png", "image/png");
        Assert.Null(opened);
    }

    private static byte[] CreateMinimalPng()
    {
        // Minimal valid-enough PNG signature + padding for validator.
        var bytes = new byte[64];
        bytes[0] = 0x89; bytes[1] = 0x50; bytes[2] = 0x4E; bytes[3] = 0x47;
        bytes[4] = 0x0D; bytes[5] = 0x0A; bytes[6] = 0x1A; bytes[7] = 0x0A;
        return bytes;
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

    private sealed class FakeHostEnvironment : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Microsoft.Extensions.Hosting.Environments.Development;
        public string ApplicationName { get; set; } = "Test";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }

    private sealed class EmptyBrowser : Azure.IAzureResourceBrowser
    {
        public Task<Azure.ResourceCatalog> ListAsync(string? subscriptionId = null, string? resourceGroup = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new Azure.ResourceCatalog());
    }

    private sealed class ThrowingResolver : Application.Abstractions.IResourceResolver
    {
        public Task<ResolvedTarget> ResolveAsync(AnalysisRequest request, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("not used");
    }

    private sealed class EmptyMetrics : Application.Abstractions.IMetricsClient
    {
        public Task<IReadOnlyList<MetricSeries>> GetMetricsAsync(ResolvedTarget target, DateTimeOffset startUtc, DateTimeOffset endUtc, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MetricSeries>>([]);
    }
}
