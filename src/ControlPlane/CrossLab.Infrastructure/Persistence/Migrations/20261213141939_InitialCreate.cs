using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrossLab.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "execution_nodes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    operating_system = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    architecture = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    agent_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    cpu_count = table.Column<int>(type: "integer", nullable: false),
                    memory_mb = table.Column<long>(type: "bigint", nullable: false),
                    capabilities = table.Column<List<string>>(type: "text[]", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    secret_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    registered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_heartbeat_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_execution_nodes", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_execution_nodes_name",
                table: "execution_nodes",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_execution_nodes_status",
                table: "execution_nodes",
                column: "status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "execution_nodes");
        }
    }
}
