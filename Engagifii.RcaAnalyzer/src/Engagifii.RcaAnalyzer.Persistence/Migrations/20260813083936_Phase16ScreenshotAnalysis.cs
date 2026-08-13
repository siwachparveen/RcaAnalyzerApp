using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Engagifii.RcaAnalyzer.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase16ScreenshotAnalysis : Migration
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
                migrationBuilder.Sql("""
                    ALTER TABLE [AnalysisRuns] ADD [AnalysisSource] nvarchar(32) NOT NULL CONSTRAINT DF_AnalysisRuns_AnalysisSource DEFAULT N'Manual';
                    ALTER TABLE [AnalysisRuns] ADD [ScreenshotAnalysisId] uniqueidentifier NULL;
                    CREATE TABLE [ScreenshotAnalyses] (
                        [Id] uniqueidentifier NOT NULL,
                        [UploadedByUserId] uniqueidentifier NOT NULL,
                        [AnalysisRunId] uniqueidentifier NULL,
                        [StorageKey] nvarchar(500) NOT NULL,
                        [OriginalFileName] nvarchar(260) NOT NULL,
                        [ContentType] nvarchar(100) NOT NULL,
                        [FileSizeBytes] bigint NOT NULL,
                        [UploadedAtUtc] datetimeoffset NOT NULL,
                        [ExtractionStatus] nvarchar(40) NOT NULL,
                        [ValidationStatus] nvarchar(40) NOT NULL,
                        [ExtractedContextJson] nvarchar(max) NULL,
                        [ValidationResultJson] nvarchar(max) NULL,
                        [EditedContextJson] nvarchar(max) NULL,
                        [MatchedResourceJson] nvarchar(max) NULL,
                        [Environment] nvarchar(64) NULL,
                        [CorrelationId] nvarchar(64) NULL,
                        [OverrideReason] nvarchar(500) NULL,
                        [ProviderName] nvarchar(64) NOT NULL,
                        CONSTRAINT [PK_ScreenshotAnalyses] PRIMARY KEY ([Id]),
                        CONSTRAINT [FK_ScreenshotAnalyses_Users_UploadedByUserId] FOREIGN KEY ([UploadedByUserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE,
                        CONSTRAINT [FK_ScreenshotAnalyses_AnalysisRuns_AnalysisRunId] FOREIGN KEY ([AnalysisRunId]) REFERENCES [AnalysisRuns] ([Id]) ON DELETE SET NULL
                    );
                    CREATE INDEX [IX_ScreenshotAnalyses_UploadedByUserId] ON [ScreenshotAnalyses] ([UploadedByUserId]);
                    CREATE INDEX [IX_ScreenshotAnalyses_UploadedAtUtc] ON [ScreenshotAnalyses] ([UploadedAtUtc]);
                    CREATE INDEX [IX_ScreenshotAnalyses_CorrelationId] ON [ScreenshotAnalyses] ([CorrelationId]);
                    CREATE INDEX [IX_ScreenshotAnalyses_AnalysisRunId] ON [ScreenshotAnalyses] ([AnalysisRunId]);
                    """);
                return;
            }

            migrationBuilder.AddColumn<string>(
                name: "AnalysisSource",
                table: "AnalysisRuns",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "Manual");

            migrationBuilder.AddColumn<Guid>(
                name: "ScreenshotAnalysisId",
                table: "AnalysisRuns",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ScreenshotAnalyses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UploadedByUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    AnalysisRunId = table.Column<Guid>(type: "TEXT", nullable: true),
                    StorageKey = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    OriginalFileName = table.Column<string>(type: "TEXT", maxLength: 260, nullable: false),
                    ContentType = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    FileSizeBytes = table.Column<long>(type: "INTEGER", nullable: false),
                    UploadedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    ExtractionStatus = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    ValidationStatus = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    ExtractedContextJson = table.Column<string>(type: "TEXT", nullable: true),
                    ValidationResultJson = table.Column<string>(type: "TEXT", nullable: true),
                    EditedContextJson = table.Column<string>(type: "TEXT", nullable: true),
                    MatchedResourceJson = table.Column<string>(type: "TEXT", nullable: true),
                    Environment = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    CorrelationId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    OverrideReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    ProviderName = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScreenshotAnalyses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ScreenshotAnalyses_AnalysisRuns_AnalysisRunId",
                        column: x => x.AnalysisRunId,
                        principalTable: "AnalysisRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ScreenshotAnalyses_Users_UploadedByUserId",
                        column: x => x.UploadedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(name: "IX_ScreenshotAnalyses_AnalysisRunId", table: "ScreenshotAnalyses", column: "AnalysisRunId");
            migrationBuilder.CreateIndex(name: "IX_ScreenshotAnalyses_CorrelationId", table: "ScreenshotAnalyses", column: "CorrelationId");
            migrationBuilder.CreateIndex(name: "IX_ScreenshotAnalyses_UploadedAtUtc", table: "ScreenshotAnalyses", column: "UploadedAtUtc");
            migrationBuilder.CreateIndex(name: "IX_ScreenshotAnalyses_UploadedByUserId", table: "ScreenshotAnalyses", column: "UploadedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "ScreenshotAnalyses");
            migrationBuilder.DropColumn(name: "AnalysisSource", table: "AnalysisRuns");
            migrationBuilder.DropColumn(name: "ScreenshotAnalysisId", table: "AnalysisRuns");
        }
    }
}
