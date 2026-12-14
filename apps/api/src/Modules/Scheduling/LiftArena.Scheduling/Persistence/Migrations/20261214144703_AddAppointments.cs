using System;
using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Scheduling.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAppointments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "appointments",
                schema: "scheduling",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: false),
                    service_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_gym_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    member_gym_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    member_plan_id = table.Column<Guid>(type: "uuid", nullable: true),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    respond_by = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_by_gym_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cancellation_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_appointments", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_appointments_gym_id_member_gym_user_id_starts_at",
                schema: "scheduling",
                table: "appointments",
                columns: new[] { "gym_id", "member_gym_user_id", "starts_at" });

            migrationBuilder.CreateIndex(
                name: "ix_appointments_gym_id_provider_gym_user_id_starts_at",
                schema: "scheduling",
                table: "appointments",
                columns: new[] { "gym_id", "provider_gym_user_id", "starts_at" });

            migrationBuilder.CreateIndex(
                name: "ix_appointments_respond_by",
                schema: "scheduling",
                table: "appointments",
                column: "respond_by",
                filter: "status = 'Requested'");

            // A provider can't have two active appointments at once, enforced by Postgres like spaces for classes
            // (btree_gist is already installed by AddClassSchedules). Declined, expired, cancelled ones free the time.
            migrationBuilder.Sql("""
                ALTER TABLE scheduling.appointments ADD CONSTRAINT ex_appointments_provider_time
                EXCLUDE USING gist (provider_gym_user_id WITH =, tstzrange(starts_at, ends_at) WITH &&) WHERE (status IN ('Requested', 'Confirmed'));
                """);

            migrationBuilder.GrantAppAccess("scheduling");
            migrationBuilder.EnableTenantIsolation("scheduling", "appointments");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "appointments",
                schema: "scheduling");
        }
    }
}
