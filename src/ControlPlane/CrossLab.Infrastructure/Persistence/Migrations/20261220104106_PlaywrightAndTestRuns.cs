using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrossLab.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PlaywrightAndTestRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "engine",
                table: "browser_sessions",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Selenium");

            migrationBuilder.AddColumn<bool>(
                name: "record_video",
                table: "browser_sessions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<List<string>>(
                name: "tags",
                table: "browser_sessions",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<string>(
                name: "test_name",
                table: "browser_sessions",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "test_run_id",
                table: "browser_sessions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "test_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    branch = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    commit_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    external_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    tags = table.Column<List<string>>(type: "text[]", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    summary = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_test_runs", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_browser_sessions_test_run_id",
                table: "browser_sessions",
                column: "test_run_id");

            migrationBuilder.CreateIndex(
                name: "IX_test_runs_started_at",
                table: "test_runs",
                column: "started_at");

            migrationBuilder.AddForeignKey(
                name: "FK_browser_sessions_test_runs_test_run_id",
                table: "browser_sessions",
                column: "test_run_id",
                principalTable: "test_runs",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_browser_sessions_test_runs_test_run_id",
                table: "browser_sessions");

            migrationBuilder.DropTable(
                name: "test_runs");

            migrationBuilder.DropIndex(
                name: "IX_browser_sessions_test_run_id",
                table: "browser_sessions");

            migrationBuilder.DropColumn(
                name: "engine",
                table: "browser_sessions");

            migrationBuilder.DropColumn(
                name: "record_video",
                table: "browser_sessions");

            migrationBuilder.DropColumn(
                name: "tags",
                table: "browser_sessions");

            migrationBuilder.DropColumn(
                name: "test_name",
                table: "browser_sessions");

            migrationBuilder.DropColumn(
                name: "test_run_id",
                table: "browser_sessions");
        }
    }
}
