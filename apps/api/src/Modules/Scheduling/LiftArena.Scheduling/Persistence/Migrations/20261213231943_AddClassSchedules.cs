using System;
using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Scheduling.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddClassSchedules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "class_schedules",
                schema: "scheduling",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: false),
                    class_type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    space_id = table.Column<Guid>(type: "uuid", nullable: false),
                    trainer_gym_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    days_of_week_mask = table.Column<int>(type: "integer", nullable: false),
                    start_time_local = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    duration_minutes = table.Column<int>(type: "integer", nullable: false),
                    capacity = table.Column<int>(type: "integer", nullable: false),
                    min_participants = table.Column<int>(type: "integer", nullable: true),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_until = table.Column<DateOnly>(type: "date", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_class_schedules", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "class_sessions",
                schema: "scheduling",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: false),
                    class_type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    space_id = table.Column<Guid>(type: "uuid", nullable: false),
                    schedule_id = table.Column<Guid>(type: "uuid", nullable: true),
                    trainer_gym_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    capacity = table.Column<int>(type: "integer", nullable: false),
                    min_participants = table.Column<int>(type: "integer", nullable: true),
                    booked_count = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    cancellation_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    is_edited = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_class_sessions", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_class_schedules_gym_id_location_id",
                schema: "scheduling",
                table: "class_schedules",
                columns: new[] { "gym_id", "location_id" });

            migrationBuilder.CreateIndex(
                name: "ix_class_sessions_gym_id_location_id_starts_at",
                schema: "scheduling",
                table: "class_sessions",
                columns: new[] { "gym_id", "location_id", "starts_at" });

            migrationBuilder.CreateIndex(
                name: "ix_class_sessions_schedule_id_starts_at",
                schema: "scheduling",
                table: "class_sessions",
                columns: new[] { "schedule_id", "starts_at" },
                unique: true,
                filter: "schedule_id IS NOT NULL");

            // No two scheduled sessions in one space at the same time, enforced by Postgres (needs btree_gist for "space_id WITH =").
            // Cancelled sessions free the space. Azure: btree_gist must be allow-listed (azure.extensions) before deploy.
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");
            migrationBuilder.Sql("""
                ALTER TABLE scheduling.class_sessions ADD CONSTRAINT ex_class_sessions_space_time
                EXCLUDE USING gist (space_id WITH =, tstzrange(starts_at, ends_at) WITH &&) WHERE (status = 'Scheduled');
                """);

            migrationBuilder.GrantAppAccess("scheduling");
            migrationBuilder.EnableTenantIsolation("scheduling", "class_schedules");
            migrationBuilder.EnableTenantIsolation("scheduling", "class_sessions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "class_schedules",
                schema: "scheduling");

            migrationBuilder.DropTable(
                name: "class_sessions",
                schema: "scheduling");
        }
    }
}
