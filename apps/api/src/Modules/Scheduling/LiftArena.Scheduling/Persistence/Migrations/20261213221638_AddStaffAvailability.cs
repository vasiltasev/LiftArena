using System;
using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Scheduling.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStaffAvailability : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "service_providers",
                schema: "scheduling",
                columns: table => new
                {
                    service_id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_service_providers", x => new { x.service_id, x.gym_user_id });
                });

            migrationBuilder.CreateTable(
                name: "staff_availability",
                schema: "scheduling",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day_of_week = table.Column<string>(type: "text", nullable: false),
                    start_time_local = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    end_time_local = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: true),
                    valid_until = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_staff_availability", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_service_providers_gym_id_gym_user_id",
                schema: "scheduling",
                table: "service_providers",
                columns: new[] { "gym_id", "gym_user_id" });

            migrationBuilder.CreateIndex(
                name: "ix_staff_availability_gym_id_gym_user_id",
                schema: "scheduling",
                table: "staff_availability",
                columns: new[] { "gym_id", "gym_user_id" });

            migrationBuilder.GrantAppAccess("scheduling");
            migrationBuilder.EnableTenantIsolation("scheduling", "service_providers");
            migrationBuilder.EnableTenantIsolation("scheduling", "staff_availability");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "service_providers",
                schema: "scheduling");

            migrationBuilder.DropTable(
                name: "staff_availability",
                schema: "scheduling");
        }
    }
}
