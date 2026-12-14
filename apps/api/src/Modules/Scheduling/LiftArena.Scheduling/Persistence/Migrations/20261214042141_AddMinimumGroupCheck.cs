using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Scheduling.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMinimumGroupCheck : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "min_checked_at",
                schema: "scheduling",
                table: "class_sessions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "run_anyway",
                schema: "scheduling",
                table: "class_sessions",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "min_checked_at",
                schema: "scheduling",
                table: "class_sessions");

            migrationBuilder.DropColumn(
                name: "run_anyway",
                schema: "scheduling",
                table: "class_sessions");
        }
    }
}
