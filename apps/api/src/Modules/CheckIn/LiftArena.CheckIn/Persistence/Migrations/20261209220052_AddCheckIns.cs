using System;
using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.CheckIn.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCheckIns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "check_ins",
                schema: "checkin",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    service_id = table.Column<Guid>(type: "uuid", nullable: true),
                    checked_in_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    method = table.Column<string>(type: "text", nullable: false),
                    result = table.Column<string>(type: "text", nullable: false),
                    denial_reason = table.Column<string>(type: "text", nullable: true),
                    member_plan_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_reentry = table.Column<bool>(type: "boolean", nullable: false),
                    in_grace_period = table.Column<bool>(type: "boolean", nullable: false),
                    scanned_by_gym_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    device_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_check_ins", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_check_ins_gym_user_id_checked_in_at",
                schema: "checkin",
                table: "check_ins",
                columns: new[] { "gym_user_id", "checked_in_at" });

            migrationBuilder.CreateIndex(
                name: "ix_check_ins_location_id_checked_in_at",
                schema: "checkin",
                table: "check_ins",
                columns: new[] { "location_id", "checked_in_at" });

            migrationBuilder.EnableTenantIsolation("checkin", "check_ins");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "check_ins",
                schema: "checkin");
        }
    }
}
