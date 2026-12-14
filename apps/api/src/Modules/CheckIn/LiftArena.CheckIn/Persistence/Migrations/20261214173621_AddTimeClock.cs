using System;
using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.CheckIn.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTimeClock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "time_clock_entries",
                schema: "checkin",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    clock_in_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    clock_out_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    method = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    original_clock_in_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    original_clock_out_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    edited_by_gym_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    edit_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    edited_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_time_clock_entries", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_time_clock_entries_gym_id_gym_user_id_clock_in_at",
                schema: "checkin",
                table: "time_clock_entries",
                columns: new[] { "gym_id", "gym_user_id", "clock_in_at" });

            migrationBuilder.CreateIndex(
                name: "ix_time_clock_entries_gym_id_location_id_clock_in_at",
                schema: "checkin",
                table: "time_clock_entries",
                columns: new[] { "gym_id", "location_id", "clock_in_at" });

            migrationBuilder.GrantAppAccess("checkin");
            migrationBuilder.EnableTenantIsolation("checkin", "time_clock_entries");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "time_clock_entries",
                schema: "checkin");
        }
    }
}
