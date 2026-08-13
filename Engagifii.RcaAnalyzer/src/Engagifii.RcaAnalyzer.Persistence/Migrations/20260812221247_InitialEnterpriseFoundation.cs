using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Engagifii.RcaAnalyzer.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialEnterpriseFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            var sqlServer = string.Equals(
                ActiveProvider,
                "Microsoft.EntityFrameworkCore.SqlServer",
                StringComparison.Ordinal);

            if (sqlServer)
            {
                UpSqlServer(migrationBuilder);
            }
            else
            {
                UpSqlite(migrationBuilder);
            }
        }

        private static void UpSqlServer(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE [AuditLogs] (
                    [Id] bigint NOT NULL IDENTITY,
                    [TimestampUtc] datetimeoffset NOT NULL,
                    [UserId] uniqueidentifier NULL,
                    [UserDisplayName] nvarchar(200) NULL,
                    [Action] nvarchar(100) NOT NULL,
                    [Resource] nvarchar(300) NULL,
                    [ResourceId] nvarchar(100) NULL,
                    [Environment] nvarchar(64) NULL,
                    [Success] bit NOT NULL,
                    [Result] nvarchar(200) NULL,
                    [IpAddress] nvarchar(64) NULL,
                    [CorrelationId] nvarchar(64) NULL,
                    [Details] nvarchar(max) NULL,
                    CONSTRAINT [PK_AuditLogs] PRIMARY KEY ([Id])
                );
                CREATE TABLE [AzureConnections] (
                    [Id] uniqueidentifier NOT NULL,
                    [Name] nvarchar(200) NOT NULL,
                    [Environment] nvarchar(64) NOT NULL,
                    [TenantId] nvarchar(64) NOT NULL,
                    [SubscriptionId] nvarchar(64) NOT NULL,
                    [SubscriptionDisplayName] nvarchar(max) NULL,
                    [DefaultResourceGroup] nvarchar(max) NULL,
                    [AuthMode] int NOT NULL,
                    [ClientId] nvarchar(64) NULL,
                    [ClientSecretProtected] nvarchar(max) NULL,
                    [KeyVaultSecretUri] nvarchar(500) NULL,
                    [Status] int NOT NULL,
                    [LastValidationMessage] nvarchar(1000) NULL,
                    [LastValidatedAtUtc] datetimeoffset NULL,
                    [CreatedAtUtc] datetimeoffset NOT NULL,
                    [UpdatedAtUtc] datetimeoffset NOT NULL,
                    [CreatedByUserId] uniqueidentifier NULL,
                    [IsArchived] bit NOT NULL,
                    CONSTRAINT [PK_AzureConnections] PRIMARY KEY ([Id])
                );
                CREATE TABLE [Users] (
                    [Id] uniqueidentifier NOT NULL,
                    [ExternalSubjectId] nvarchar(200) NOT NULL,
                    [Email] nvarchar(320) NOT NULL,
                    [DisplayName] nvarchar(200) NOT NULL,
                    [Organization] nvarchar(200) NULL,
                    [AuthenticationProvider] nvarchar(64) NOT NULL,
                    [Role] nvarchar(64) NOT NULL,
                    [IsDisabled] bit NOT NULL,
                    [CreatedAtUtc] datetimeoffset NOT NULL,
                    [LastLoginAtUtc] datetimeoffset NULL,
                    CONSTRAINT [PK_Users] PRIMARY KEY ([Id])
                );
                CREATE TABLE [AnalysisRuns] (
                    [Id] uniqueidentifier NOT NULL,
                    [UserId] uniqueidentifier NOT NULL,
                    [ResourceName] nvarchar(300) NOT NULL,
                    [ResourceType] nvarchar(100) NOT NULL,
                    [ResourceGroup] nvarchar(max) NULL,
                    [SubscriptionId] nvarchar(max) NULL,
                    [Environment] nvarchar(64) NOT NULL,
                    [AzureConnectionId] nvarchar(max) NULL,
                    [WindowStartUtc] datetimeoffset NOT NULL,
                    [WindowEndUtc] datetimeoffset NOT NULL,
                    [Timezone] nvarchar(16) NOT NULL,
                    [Status] int NOT NULL,
                    [RcaResult] nvarchar(200) NULL,
                    [ConfidenceLabel] nvarchar(64) NULL,
                    [FinalConclusion] nvarchar(max) NULL,
                    [ErrorMessage] nvarchar(max) NULL,
                    [CreatedAtUtc] datetimeoffset NOT NULL,
                    [CompletedAtUtc] datetimeoffset NULL,
                    [DurationSeconds] int NULL,
                    [RequestJson] nvarchar(max) NOT NULL,
                    [ReportJson] nvarchar(max) NULL,
                    [CorrelationId] nvarchar(64) NULL,
                    CONSTRAINT [PK_AnalysisRuns] PRIMARY KEY ([Id]),
                    CONSTRAINT [FK_AnalysisRuns_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
                );
                CREATE TABLE [SavedReports] (
                    [Id] uniqueidentifier NOT NULL,
                    [AnalysisRunId] uniqueidentifier NOT NULL,
                    [CreatedByUserId] uniqueidentifier NOT NULL,
                    [Title] nvarchar(300) NOT NULL,
                    [Description] nvarchar(max) NULL,
                    [TagsCsv] nvarchar(500) NOT NULL,
                    [IsArchived] bit NOT NULL,
                    [CreatedAtUtc] datetimeoffset NOT NULL,
                    [UpdatedAtUtc] datetimeoffset NOT NULL,
                    CONSTRAINT [PK_SavedReports] PRIMARY KEY ([Id]),
                    CONSTRAINT [FK_SavedReports_AnalysisRuns_AnalysisRunId] FOREIGN KEY ([AnalysisRunId]) REFERENCES [AnalysisRuns] ([Id]) ON DELETE CASCADE,
                    CONSTRAINT [FK_SavedReports_Users_CreatedByUserId] FOREIGN KEY ([CreatedByUserId]) REFERENCES [Users] ([Id]) ON DELETE NO ACTION
                );
                CREATE INDEX [IX_AnalysisRuns_CreatedAtUtc] ON [AnalysisRuns] ([CreatedAtUtc]);
                CREATE INDEX [IX_AnalysisRuns_Environment] ON [AnalysisRuns] ([Environment]);
                CREATE INDEX [IX_AnalysisRuns_ResourceName] ON [AnalysisRuns] ([ResourceName]);
                CREATE INDEX [IX_AnalysisRuns_Status] ON [AnalysisRuns] ([Status]);
                CREATE INDEX [IX_AnalysisRuns_UserId] ON [AnalysisRuns] ([UserId]);
                CREATE INDEX [IX_AuditLogs_Action] ON [AuditLogs] ([Action]);
                CREATE INDEX [IX_AuditLogs_Environment] ON [AuditLogs] ([Environment]);
                CREATE INDEX [IX_AuditLogs_Success] ON [AuditLogs] ([Success]);
                CREATE INDEX [IX_AuditLogs_TimestampUtc] ON [AuditLogs] ([TimestampUtc]);
                CREATE INDEX [IX_AuditLogs_UserId] ON [AuditLogs] ([UserId]);
                CREATE INDEX [IX_AzureConnections_CreatedAtUtc] ON [AzureConnections] ([CreatedAtUtc]);
                CREATE INDEX [IX_AzureConnections_Environment] ON [AzureConnections] ([Environment]);
                CREATE INDEX [IX_SavedReports_AnalysisRunId] ON [SavedReports] ([AnalysisRunId]);
                CREATE INDEX [IX_SavedReports_CreatedAtUtc] ON [SavedReports] ([CreatedAtUtc]);
                CREATE INDEX [IX_SavedReports_CreatedByUserId] ON [SavedReports] ([CreatedByUserId]);
                CREATE INDEX [IX_SavedReports_IsArchived] ON [SavedReports] ([IsArchived]);
                CREATE INDEX [IX_Users_Email] ON [Users] ([Email]);
                CREATE UNIQUE INDEX [IX_Users_ExternalSubjectId] ON [Users] ([ExternalSubjectId]);
                """);
        }

        private static void UpSqlite(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AuditLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TimestampUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: true),
                    UserDisplayName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Action = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Resource = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    ResourceId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Environment = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Success = table.Column<bool>(type: "INTEGER", nullable: false),
                    Result = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    IpAddress = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    CorrelationId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Details = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table => table.PrimaryKey("PK_AuditLogs", x => x.Id));

            migrationBuilder.CreateTable(
                name: "AzureConnections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Environment = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    TenantId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    SubscriptionId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    SubscriptionDisplayName = table.Column<string>(type: "TEXT", nullable: true),
                    DefaultResourceGroup = table.Column<string>(type: "TEXT", nullable: true),
                    AuthMode = table.Column<int>(type: "INTEGER", nullable: false),
                    ClientId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    ClientSecretProtected = table.Column<string>(type: "TEXT", nullable: true),
                    KeyVaultSecretUri = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    LastValidationMessage = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    LastValidatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "TEXT", nullable: true),
                    IsArchived = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table => table.PrimaryKey("PK_AzureConnections", x => x.Id));

            migrationBuilder.CreateTable(
                name: "Users",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ExternalSubjectId = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Email = table.Column<string>(type: "TEXT", maxLength: 320, nullable: false),
                    DisplayName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Organization = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    AuthenticationProvider = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Role = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    IsDisabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    LastLoginAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
                },
                constraints: table => table.PrimaryKey("PK_Users", x => x.Id));

            migrationBuilder.CreateTable(
                name: "AnalysisRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ResourceName = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    ResourceType = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    ResourceGroup = table.Column<string>(type: "TEXT", nullable: true),
                    SubscriptionId = table.Column<string>(type: "TEXT", nullable: true),
                    Environment = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    AzureConnectionId = table.Column<string>(type: "TEXT", nullable: true),
                    WindowStartUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    WindowEndUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    Timezone = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    RcaResult = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ConfidenceLabel = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    FinalConclusion = table.Column<string>(type: "TEXT", nullable: true),
                    ErrorMessage = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    DurationSeconds = table.Column<int>(type: "INTEGER", nullable: true),
                    RequestJson = table.Column<string>(type: "TEXT", nullable: false),
                    ReportJson = table.Column<string>(type: "TEXT", nullable: true),
                    CorrelationId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnalysisRuns", x => x.Id);
                    table.ForeignKey(name: "FK_AnalysisRuns_Users_UserId", column: x => x.UserId, principalTable: "Users", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SavedReports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    AnalysisRunId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    Description = table.Column<string>(type: "TEXT", nullable: true),
                    TagsCsv = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    IsArchived = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavedReports", x => x.Id);
                    table.ForeignKey(name: "FK_SavedReports_AnalysisRuns_AnalysisRunId", column: x => x.AnalysisRunId, principalTable: "AnalysisRuns", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(name: "FK_SavedReports_Users_CreatedByUserId", column: x => x.CreatedByUserId, principalTable: "Users", principalColumn: "Id", onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(name: "IX_AnalysisRuns_CreatedAtUtc", table: "AnalysisRuns", column: "CreatedAtUtc");
            migrationBuilder.CreateIndex(name: "IX_AnalysisRuns_Environment", table: "AnalysisRuns", column: "Environment");
            migrationBuilder.CreateIndex(name: "IX_AnalysisRuns_ResourceName", table: "AnalysisRuns", column: "ResourceName");
            migrationBuilder.CreateIndex(name: "IX_AnalysisRuns_Status", table: "AnalysisRuns", column: "Status");
            migrationBuilder.CreateIndex(name: "IX_AnalysisRuns_UserId", table: "AnalysisRuns", column: "UserId");
            migrationBuilder.CreateIndex(name: "IX_AuditLogs_Action", table: "AuditLogs", column: "Action");
            migrationBuilder.CreateIndex(name: "IX_AuditLogs_Environment", table: "AuditLogs", column: "Environment");
            migrationBuilder.CreateIndex(name: "IX_AuditLogs_Success", table: "AuditLogs", column: "Success");
            migrationBuilder.CreateIndex(name: "IX_AuditLogs_TimestampUtc", table: "AuditLogs", column: "TimestampUtc");
            migrationBuilder.CreateIndex(name: "IX_AuditLogs_UserId", table: "AuditLogs", column: "UserId");
            migrationBuilder.CreateIndex(name: "IX_AzureConnections_CreatedAtUtc", table: "AzureConnections", column: "CreatedAtUtc");
            migrationBuilder.CreateIndex(name: "IX_AzureConnections_Environment", table: "AzureConnections", column: "Environment");
            migrationBuilder.CreateIndex(name: "IX_SavedReports_AnalysisRunId", table: "SavedReports", column: "AnalysisRunId");
            migrationBuilder.CreateIndex(name: "IX_SavedReports_CreatedAtUtc", table: "SavedReports", column: "CreatedAtUtc");
            migrationBuilder.CreateIndex(name: "IX_SavedReports_CreatedByUserId", table: "SavedReports", column: "CreatedByUserId");
            migrationBuilder.CreateIndex(name: "IX_SavedReports_IsArchived", table: "SavedReports", column: "IsArchived");
            migrationBuilder.CreateIndex(name: "IX_Users_Email", table: "Users", column: "Email");
            migrationBuilder.CreateIndex(name: "IX_Users_ExternalSubjectId", table: "Users", column: "ExternalSubjectId", unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "AuditLogs");
            migrationBuilder.DropTable(name: "AzureConnections");
            migrationBuilder.DropTable(name: "SavedReports");
            migrationBuilder.DropTable(name: "AnalysisRuns");
            migrationBuilder.DropTable(name: "Users");
        }
    }
}
