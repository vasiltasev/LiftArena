using System;
using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Tenancy.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGymOnboarding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "currency",
                schema: "tenancy",
                table: "gyms",
                type: "character(3)",
                fixedLength: true,
                maxLength: 3,
                nullable: false,
                defaultValue: "MKD");

            migrationBuilder.AddColumn<string>(
                name: "default_language",
                schema: "tenancy",
                table: "gyms",
                type: "character varying(2)",
                maxLength: 2,
                nullable: false,
                defaultValue: "mk");

            migrationBuilder.AddColumn<string>(
                name: "default_time_zone",
                schema: "tenancy",
                table: "gyms",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "Europe/Skopje");

            migrationBuilder.CreateTable(
                name: "gym_settings",
                schema: "tenancy",
                columns: table => new
                {
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_grace_period_days = table.Column<int>(type: "integer", nullable: false),
                    booking_opens_days_before = table.Column<int>(type: "integer", nullable: false),
                    booking_closes_minutes_before = table.Column<int>(type: "integer", nullable: false),
                    cancellation_cutoff_hours = table.Column<int>(type: "integer", nullable: false),
                    waitlist_promotion_cutoff_hours = table.Column<int>(type: "integer", nullable: false),
                    appointment_approval_timeout_hours = table.Column<int>(type: "integer", nullable: false),
                    min_group_decision_hours = table.Column<int>(type: "integer", nullable: false),
                    no_show_limit = table.Column<int>(type: "integer", nullable: false),
                    no_show_window_days = table.Column<int>(type: "integer", nullable: false),
                    no_show_block_days = table.Column<int>(type: "integer", nullable: false),
                    late_cancel_counts_as_no_show = table.Column<bool>(type: "boolean", nullable: false),
                    auto_checkout_minutes = table.Column<int>(type: "integer", nullable: false),
                    show_occupancy_to_members = table.Column<bool>(type: "boolean", nullable: false),
                    late_tolerance_minutes = table.Column<int>(type: "integer", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_gym_settings", x => x.gym_id);
                    table.ForeignKey(
                        name: "fk_gym_settings_gyms_gym_id",
                        column: x => x.gym_id,
                        principalSchema: "tenancy",
                        principalTable: "gyms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.GrantAppAccess("tenancy");
            migrationBuilder.EnableTenantIsolation("tenancy", "gym_settings");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "gym_settings",
                schema: "tenancy");

            migrationBuilder.DropColumn(
                name: "currency",
                schema: "tenancy",
                table: "gyms");

            migrationBuilder.DropColumn(
                name: "default_language",
                schema: "tenancy",
                table: "gyms");

            migrationBuilder.DropColumn(
                name: "default_time_zone",
                schema: "tenancy",
                table: "gyms");
        }
    }
}
