using System;
using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Tenancy.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "locations",
                schema: "tenancy",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    address = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    time_zone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    max_capacity = table.Column<int>(type: "integer", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_locations", x => x.id);
                    table.ForeignKey(
                        name: "fk_locations_gyms_gym_id",
                        column: x => x.gym_id,
                        principalSchema: "tenancy",
                        principalTable: "gyms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "location_hours",
                schema: "tenancy",
                columns: table => new
                {
                    location_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day_of_week = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    opens_time_local = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    closes_time_local = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_location_hours", x => new { x.location_id, x.day_of_week });
                    table.CheckConstraint("ck_location_hours_opens_before_closes", "opens_time_local < closes_time_local");
                    table.ForeignKey(
                        name: "fk_location_hours_locations_location_id",
                        column: x => x.location_id,
                        principalSchema: "tenancy",
                        principalTable: "locations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_staff_locations_location_id",
                schema: "tenancy",
                table: "staff_locations",
                column: "location_id");

            migrationBuilder.CreateIndex(
                name: "ix_locations_gym_id",
                schema: "tenancy",
                table: "locations",
                column: "gym_id");

            migrationBuilder.AddForeignKey(
                name: "fk_staff_locations_locations_location_id",
                schema: "tenancy",
                table: "staff_locations",
                column: "location_id",
                principalSchema: "tenancy",
                principalTable: "locations",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Every tenant table: the app role may use it, and only rows of the current gym (ADR 0002).
            migrationBuilder.GrantAppAccess("tenancy");
            migrationBuilder.EnableTenantIsolation("tenancy", "locations");
            migrationBuilder.EnableTenantIsolation("tenancy", "location_hours");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_staff_locations_locations_location_id",
                schema: "tenancy",
                table: "staff_locations");

            migrationBuilder.DropTable(
                name: "location_hours",
                schema: "tenancy");

            migrationBuilder.DropTable(
                name: "locations",
                schema: "tenancy");

            migrationBuilder.DropIndex(
                name: "ix_staff_locations_location_id",
                schema: "tenancy",
                table: "staff_locations");
        }
    }
}
