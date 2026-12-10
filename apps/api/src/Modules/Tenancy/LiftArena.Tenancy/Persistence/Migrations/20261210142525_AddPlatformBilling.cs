using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Tenancy.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPlatformBilling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "last_trial_reminder_days",
                schema: "tenancy",
                table: "gyms",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "paid_until",
                schema: "tenancy",
                table: "gyms",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "last_trial_reminder_days",
                schema: "tenancy",
                table: "gyms");

            migrationBuilder.DropColumn(
                name: "paid_until",
                schema: "tenancy",
                table: "gyms");
        }
    }
}
