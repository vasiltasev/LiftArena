using System;
using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Tenancy.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStaffInvitations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "staff_step_skipped_at",
                schema: "tenancy",
                table: "gyms",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "staff_invitations",
                schema: "tenancy",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    invited_by_gym_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    token_version = table.Column<int>(type: "integer", nullable: false),
                    accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    accepted_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_staff_invitations", x => x.id);
                    table.ForeignKey(
                        name: "fk_staff_invitations_gyms_gym_id",
                        column: x => x.gym_id,
                        principalSchema: "tenancy",
                        principalTable: "gyms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "staff_invitation_locations",
                schema: "tenancy",
                columns: table => new
                {
                    invitation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_staff_invitation_locations", x => new { x.invitation_id, x.location_id });
                    table.ForeignKey(
                        name: "fk_staff_invitation_locations_locations_location_id",
                        column: x => x.location_id,
                        principalSchema: "tenancy",
                        principalTable: "locations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_staff_invitation_locations_staff_invitations_invitation_id",
                        column: x => x.invitation_id,
                        principalSchema: "tenancy",
                        principalTable: "staff_invitations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_staff_invitation_locations_location_id",
                schema: "tenancy",
                table: "staff_invitation_locations",
                column: "location_id");

            migrationBuilder.CreateIndex(
                name: "ix_staff_invitations_gym_id_email",
                schema: "tenancy",
                table: "staff_invitations",
                columns: new[] { "gym_id", "email" },
                unique: true,
                filter: "accepted_at IS NULL AND cancelled_at IS NULL");

            migrationBuilder.GrantAppAccess("tenancy");
            migrationBuilder.EnableTenantIsolation("tenancy", "staff_invitations");
            migrationBuilder.EnableTenantIsolation("tenancy", "staff_invitation_locations");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "staff_invitation_locations",
                schema: "tenancy");

            migrationBuilder.DropTable(
                name: "staff_invitations",
                schema: "tenancy");

            migrationBuilder.DropColumn(
                name: "staff_step_skipped_at",
                schema: "tenancy",
                table: "gyms");
        }
    }
}
