using System;
using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Scheduling.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAppointmentSeries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "series_id",
                schema: "scheduling",
                table: "appointments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "appointment_series",
                schema: "scheduling",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    service_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_gym_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    member_gym_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_appointment_series", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_appointments_series_id",
                schema: "scheduling",
                table: "appointments",
                column: "series_id");

            migrationBuilder.CreateIndex(
                name: "ix_appointment_series_member_gym_user_id",
                schema: "scheduling",
                table: "appointment_series",
                column: "member_gym_user_id");

            migrationBuilder.AddForeignKey(
                name: "fk_appointments_appointment_series_series_id",
                schema: "scheduling",
                table: "appointments",
                column: "series_id",
                principalSchema: "scheduling",
                principalTable: "appointment_series",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.GrantAppAccess("scheduling");
            migrationBuilder.EnableTenantIsolation("scheduling", "appointment_series");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DisableTenantIsolation("scheduling", "appointment_series");

            migrationBuilder.DropForeignKey(
                name: "fk_appointments_appointment_series_series_id",
                schema: "scheduling",
                table: "appointments");

            migrationBuilder.DropTable(
                name: "appointment_series",
                schema: "scheduling");

            migrationBuilder.DropIndex(
                name: "ix_appointments_series_id",
                schema: "scheduling",
                table: "appointments");

            migrationBuilder.DropColumn(
                name: "series_id",
                schema: "scheduling",
                table: "appointments");
        }
    }
}
