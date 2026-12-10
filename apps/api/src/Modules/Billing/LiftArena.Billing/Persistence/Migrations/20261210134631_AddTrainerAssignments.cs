using System;
using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Billing.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTrainerAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "trainer_gym_user_id",
                schema: "billing",
                table: "member_plans",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "trainer_assignments",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    trainer_gym_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    member_gym_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    member_plan_id = table.Column<Guid>(type: "uuid", nullable: true),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_trainer_assignments", x => x.id);
                    table.ForeignKey(
                        name: "fk_trainer_assignments_member_plans_member_plan_id",
                        column: x => x.member_plan_id,
                        principalSchema: "billing",
                        principalTable: "member_plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_trainer_assignments_member_gym_user_id",
                schema: "billing",
                table: "trainer_assignments",
                column: "member_gym_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_trainer_assignments_member_plan_id",
                schema: "billing",
                table: "trainer_assignments",
                column: "member_plan_id",
                unique: true,
                filter: "member_plan_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_trainer_assignments_trainer_gym_user_id",
                schema: "billing",
                table: "trainer_assignments",
                column: "trainer_gym_user_id");

            migrationBuilder.EnableTenantIsolation("billing", "trainer_assignments");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "trainer_assignments",
                schema: "billing");

            migrationBuilder.DropColumn(
                name: "trainer_gym_user_id",
                schema: "billing",
                table: "member_plans");
        }
    }
}
