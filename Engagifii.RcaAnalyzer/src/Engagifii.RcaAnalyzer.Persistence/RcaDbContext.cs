using Engagifii.RcaAnalyzer.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Engagifii.RcaAnalyzer.Persistence;

public sealed class RcaDbContext : DbContext
{
    public RcaDbContext(DbContextOptions<RcaDbContext> options) : base(options)
    {
    }

    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<AzureConnection> AzureConnections => Set<AzureConnection>();
    public DbSet<AnalysisRun> AnalysisRuns => Set<AnalysisRun>();
    public DbSet<SavedRcaReport> SavedReports => Set<SavedRcaReport>();
    public DbSet<AuditLogEntry> AuditLogs => Set<AuditLogEntry>();
    public DbSet<UserEnvironmentAccess> UserEnvironmentAccess => Set<UserEnvironmentAccess>();
    public DbSet<ScreenshotAnalysis> ScreenshotAnalyses => Set<ScreenshotAnalysis>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        if (Database.IsSqlite())
        {
            configurationBuilder.Properties<DateTimeOffset>().HaveConversion<SqliteDateTimeOffsetConverter>();
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AppUser>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.ExternalSubjectId).IsUnique();
            e.HasIndex(x => x.Email);
            e.Property(x => x.Email).HasMaxLength(320);
            e.Property(x => x.DisplayName).HasMaxLength(200);
            e.Property(x => x.Role).HasMaxLength(64);
            e.Property(x => x.AuthenticationProvider).HasMaxLength(64);
            e.Property(x => x.Organization).HasMaxLength(200);
            e.Property(x => x.ExternalSubjectId).HasMaxLength(200);
        });

        modelBuilder.Entity<AzureConnection>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Environment);
            e.HasIndex(x => x.CreatedAtUtc);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Environment).HasMaxLength(64);
            e.Property(x => x.TenantId).HasMaxLength(64);
            e.Property(x => x.SubscriptionId).HasMaxLength(64);
            e.Property(x => x.ClientId).HasMaxLength(64);
            e.Property(x => x.KeyVaultSecretUri).HasMaxLength(500);
            e.Property(x => x.LastValidationMessage).HasMaxLength(1000);
            // ClientSecretProtected is never projected to UI.
        });

        modelBuilder.Entity<AnalysisRun>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.CreatedAtUtc);
            e.HasIndex(x => x.UserId);
            e.HasIndex(x => x.ResourceName);
            e.HasIndex(x => x.Environment);
            e.HasIndex(x => x.Status);
            e.Property(x => x.ResourceName).HasMaxLength(300);
            e.Property(x => x.ResourceType).HasMaxLength(100);
            e.Property(x => x.Environment).HasMaxLength(64);
            e.Property(x => x.Timezone).HasMaxLength(16);
            e.Property(x => x.ConfidenceLabel).HasMaxLength(64);
            e.Property(x => x.RcaResult).HasMaxLength(200);
            e.Property(x => x.CorrelationId).HasMaxLength(64);
            e.Property(x => x.AnalysisSource).HasMaxLength(32);
            e.HasOne(x => x.User).WithMany(u => u.AnalysisRuns).HasForeignKey(x => x.UserId);
        });

        modelBuilder.Entity<ScreenshotAnalysis>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.UploadedByUserId);
            e.HasIndex(x => x.UploadedAtUtc);
            e.HasIndex(x => x.CorrelationId);
            e.HasIndex(x => x.AnalysisRunId);
            e.Property(x => x.StorageKey).HasMaxLength(500);
            e.Property(x => x.OriginalFileName).HasMaxLength(260);
            e.Property(x => x.ContentType).HasMaxLength(100);
            e.Property(x => x.ExtractionStatus).HasMaxLength(40);
            e.Property(x => x.ValidationStatus).HasMaxLength(40);
            e.Property(x => x.Environment).HasMaxLength(64);
            e.Property(x => x.CorrelationId).HasMaxLength(64);
            e.Property(x => x.ProviderName).HasMaxLength(64);
            e.Property(x => x.OverrideReason).HasMaxLength(500);
            e.HasOne(x => x.UploadedByUser).WithMany().HasForeignKey(x => x.UploadedByUserId);
            e.HasOne(x => x.AnalysisRun).WithMany().HasForeignKey(x => x.AnalysisRunId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<SavedRcaReport>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.CreatedAtUtc);
            e.HasIndex(x => x.CreatedByUserId);
            e.HasIndex(x => x.IsArchived);
            e.Property(x => x.Title).HasMaxLength(300);
            e.Property(x => x.TagsCsv).HasMaxLength(500);
            e.HasOne(x => x.AnalysisRun).WithMany(a => a.SavedReports).HasForeignKey(x => x.AnalysisRunId);
            e.HasOne(x => x.CreatedByUser).WithMany(u => u.SavedReports).HasForeignKey(x => x.CreatedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AuditLogEntry>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.TimestampUtc);
            e.HasIndex(x => x.UserId);
            e.HasIndex(x => x.Action);
            e.HasIndex(x => x.Environment);
            e.HasIndex(x => x.Success);
            e.Property(x => x.Action).HasMaxLength(100);
            e.Property(x => x.Resource).HasMaxLength(300);
            e.Property(x => x.ResourceId).HasMaxLength(100);
            e.Property(x => x.Environment).HasMaxLength(64);
            e.Property(x => x.Result).HasMaxLength(200);
            e.Property(x => x.IpAddress).HasMaxLength(64);
            e.Property(x => x.CorrelationId).HasMaxLength(64);
            e.Property(x => x.UserDisplayName).HasMaxLength(200);
            e.Property(x => x.UserAgent).HasMaxLength(400);
            e.Property(x => x.ResourceType).HasMaxLength(100);
        });

        modelBuilder.Entity<UserEnvironmentAccess>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.Environment }).IsUnique();
            e.Property(x => x.Environment).HasMaxLength(64);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
        });
    }
}
