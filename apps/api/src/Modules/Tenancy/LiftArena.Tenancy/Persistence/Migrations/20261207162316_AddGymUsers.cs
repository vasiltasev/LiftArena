using System;
using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Tenancy.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGymUsers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "gym_users",
                schema: "tenancy",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    home_location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    joined_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_gym_users", x => x.id);
                    table.ForeignKey(
                        name: "fk_gym_users_gyms_gym_id",
                        column: x => x.gym_id,
                        principalSchema: "tenancy",
                        principalTable: "gyms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "gym_user_roles",
                schema: "tenancy",
                columns: table => new
                {
                    gym_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_gym_user_roles", x => new { x.gym_user_id, x.role });
                    table.ForeignKey(
                        name: "fk_gym_user_roles_gym_users_gym_user_id",
                        column: x => x.gym_user_id,
                        principalSchema: "tenancy",
                        principalTable: "gym_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "staff_locations",
                schema: "tenancy",
                columns: table => new
                {
                    gym_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_staff_locations", x => new { x.gym_user_id, x.location_id });
                    table.ForeignKey(
                        name: "fk_staff_locations_gym_users_gym_user_id",
                        column: x => x.gym_user_id,
                        principalSchema: "tenancy",
                        principalTable: "gym_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_gym_users_gym_id_user_id",
                schema: "tenancy",
                table: "gym_users",
                columns: new[] { "gym_id", "user_id" },
                unique: true);

            // Hand-written: the app role may use the schema, and each tenant table gets row-level security (ADR 0002).
            migrationBuilder.GrantAppAccess("tenancy");
            migrationBuilder.EnableTenantIsolation("tenancy", "gym_users");
            migrationBuilder.EnableTenantIsolation("tenancy", "gym_user_roles");
            migrationBuilder.EnableTenantIsolation("tenancy", "staff_locations");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RevokeAppAccess("tenancy");

            migrationBuilder.DropTable(
                name: "gym_user_roles",
                schema: "tenancy");

            migrationBuilder.DropTable(
                name: "staff_locations",
                schema: "tenancy");

            migrationBuilder.DropTable(
                name: "gym_users",
                schema: "tenancy");
        }
    }
}
