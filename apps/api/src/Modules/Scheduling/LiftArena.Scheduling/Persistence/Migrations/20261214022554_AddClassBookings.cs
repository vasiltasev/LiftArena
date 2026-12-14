using System;
using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Scheduling.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddClassBookings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "booking_restrictions",
                schema: "scheduling",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    lifted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    lifted_by_gym_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_booking_restrictions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "class_bookings",
                schema: "scheduling",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    class_session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    member_plan_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    booked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    attended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_class_bookings", x => x.id);
                    table.ForeignKey(
                        name: "fk_class_bookings_class_sessions_class_session_id",
                        column: x => x.class_session_id,
                        principalSchema: "scheduling",
                        principalTable: "class_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_booking_restrictions_gym_id_gym_user_id",
                schema: "scheduling",
                table: "booking_restrictions",
                columns: new[] { "gym_id", "gym_user_id" });

            migrationBuilder.CreateIndex(
                name: "ix_class_bookings_class_session_id_gym_user_id",
                schema: "scheduling",
                table: "class_bookings",
                columns: new[] { "class_session_id", "gym_user_id" },
                unique: true,
                filter: "status = 'Booked'");

            migrationBuilder.CreateIndex(
                name: "ix_class_bookings_gym_id_gym_user_id",
                schema: "scheduling",
                table: "class_bookings",
                columns: new[] { "gym_id", "gym_user_id" });

            migrationBuilder.GrantAppAccess("scheduling");
            migrationBuilder.EnableTenantIsolation("scheduling", "class_bookings");
            migrationBuilder.EnableTenantIsolation("scheduling", "booking_restrictions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "booking_restrictions",
                schema: "scheduling");

            migrationBuilder.DropTable(
                name: "class_bookings",
                schema: "scheduling");
        }
    }
}
