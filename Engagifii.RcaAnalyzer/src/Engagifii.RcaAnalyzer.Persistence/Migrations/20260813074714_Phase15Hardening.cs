using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Engagifii.RcaAnalyzer.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase15Hardening : Migration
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
                    ALTER TABLE [AuditLogs] ADD [ResourceType] nvarchar(100) NULL;
                    ALTER TABLE [AuditLogs] ADD [UserAgent] nvarchar(400) NULL;
                    CREATE TABLE [UserEnvironmentAccess] (
                        [Id] uniqueidentifier NOT NULL,
                        [UserId] uniqueidentifier NOT NULL,
                        [Environment] nvarchar(64) NOT NULL,
                        [GrantedAtUtc] datetimeoffset NOT NULL,
                        [GrantedByUserId] uniqueidentifier NULL,
                        CONSTRAINT [PK_UserEnvironmentAccess] PRIMARY KEY ([Id]),
                        CONSTRAINT [FK_UserEnvironmentAccess_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
                    );
                    CREATE UNIQUE INDEX [IX_UserEnvironmentAccess_UserId_Environment] ON [UserEnvironmentAccess] ([UserId], [Environment]);
                    """);
                return;
            }

            migrationBuilder.AddColumn<string>(name: "ResourceType", table: "AuditLogs", type: "TEXT", maxLength: 100, nullable: true);
            migrationBuilder.AddColumn<string>(name: "UserAgent", table: "AuditLogs", type: "TEXT", maxLength: 400, nullable: true);
            migrationBuilder.CreateTable(
                name: "UserEnvironmentAccess",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Environment = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    GrantedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    GrantedByUserId = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserEnvironmentAccess", x => x.Id);
                    table.ForeignKey(name: "FK_UserEnvironmentAccess_Users_UserId", column: x => x.UserId, principalTable: "Users", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
                });
            migrationBuilder.CreateIndex(name: "IX_UserEnvironmentAccess_UserId_Environment", table: "UserEnvironmentAccess", columns: new[] { "UserId", "Environment" }, unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "UserEnvironmentAccess");
            migrationBuilder.DropColumn(name: "ResourceType", table: "AuditLogs");
            migrationBuilder.DropColumn(name: "UserAgent", table: "AuditLogs");
        }
    }
}
