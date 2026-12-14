using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Billing.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTrainerChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_trainer_assignments_member_plan_id",
                schema: "billing",
                table: "trainer_assignments");

            migrationBuilder.AddColumn<string>(
                name: "assign_reason",
                schema: "billing",
                table: "trainer_assignments",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "assigned_by_gym_user_id",
                schema: "billing",
                table: "trainer_assignments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_trainer_assignments_member_plan_id",
                schema: "billing",
                table: "trainer_assignments",
                column: "member_plan_id",
                unique: true,
                filter: "member_plan_id IS NOT NULL AND ends_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_trainer_assignments_member_plan_id",
                schema: "billing",
                table: "trainer_assignments");

            migrationBuilder.DropColumn(
                name: "assign_reason",
                schema: "billing",
                table: "trainer_assignments");

            migrationBuilder.DropColumn(
                name: "assigned_by_gym_user_id",
                schema: "billing",
                table: "trainer_assignments");

            migrationBuilder.CreateIndex(
                name: "ix_trainer_assignments_member_plan_id",
                schema: "billing",
                table: "trainer_assignments",
                column: "member_plan_id",
                unique: true,
                filter: "member_plan_id IS NOT NULL");
        }
    }
}
