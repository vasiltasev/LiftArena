using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Billing.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNoticeTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "expiry_notice_for",
                schema: "billing",
                table: "member_plans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "grace_notice_for",
                schema: "billing",
                table: "member_plans",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "expiry_notice_for",
                schema: "billing",
                table: "member_plans");

            migrationBuilder.DropColumn(
                name: "grace_notice_for",
                schema: "billing",
                table: "member_plans");
        }
    }
}
