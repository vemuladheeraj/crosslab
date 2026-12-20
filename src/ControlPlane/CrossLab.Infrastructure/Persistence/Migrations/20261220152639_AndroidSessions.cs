using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CrossLab.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AndroidSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "adb_serial",
                table: "browser_sessions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "avd_name",
                table: "browser_sessions",
                type: "character varying(63)",
                maxLength: 63,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "emulator_instance_id",
                table: "browser_sessions",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "adb_serial",
                table: "browser_sessions");

            migrationBuilder.DropColumn(
                name: "avd_name",
                table: "browser_sessions");

            migrationBuilder.DropColumn(
                name: "emulator_instance_id",
                table: "browser_sessions");
        }
    }
}
