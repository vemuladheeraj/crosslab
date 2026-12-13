using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrossLab.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BrowserSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "gateway_url",
                table: "execution_nodes",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "browser_sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    environment_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    browser = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    browser_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    image = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    mode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    cleanup_state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    node_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cpu_limit = table.Column<double>(type: "double precision", nullable: false),
                    memory_mb = table.Column<int>(type: "integer", nullable: false),
                    timeout_minutes = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    state_changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ready_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    failure_reason = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    access_token_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    runtime_secret = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    webdriver_session_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_browser_sessions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "session_artifacts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    file_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    content_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_session_artifacts", x => x.id);
                    table.ForeignKey(
                        name: "FK_session_artifacts_browser_sessions_session_id",
                        column: x => x.session_id,
                        principalTable: "browser_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "session_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    message = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_session_events", x => x.id);
                    table.ForeignKey(
                        name: "FK_session_events_browser_sessions_session_id",
                        column: x => x.session_id,
                        principalTable: "browser_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_browser_sessions_cleanup_state",
                table: "browser_sessions",
                column: "cleanup_state");

            migrationBuilder.CreateIndex(
                name: "IX_browser_sessions_created_at",
                table: "browser_sessions",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "IX_browser_sessions_state",
                table: "browser_sessions",
                column: "state");

            migrationBuilder.CreateIndex(
                name: "IX_session_artifacts_created_at",
                table: "session_artifacts",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "IX_session_artifacts_session_id",
                table: "session_artifacts",
                column: "session_id");

            migrationBuilder.CreateIndex(
                name: "IX_session_events_session_id",
                table: "session_events",
                column: "session_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "session_artifacts");

            migrationBuilder.DropTable(
                name: "session_events");

            migrationBuilder.DropTable(
                name: "browser_sessions");

            migrationBuilder.DropColumn(
                name: "gateway_url",
                table: "execution_nodes");
        }
    }
}
