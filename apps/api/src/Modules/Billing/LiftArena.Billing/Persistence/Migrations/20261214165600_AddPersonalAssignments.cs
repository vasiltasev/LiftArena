using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Billing.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPersonalAssignments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_trainer_assignments_personal",
                schema: "billing",
                table: "trainer_assignments",
                columns: new[] { "trainer_gym_user_id", "member_gym_user_id" },
                unique: true,
                filter: "type = 'Personal' AND ends_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_trainer_assignments_personal",
                schema: "billing",
                table: "trainer_assignments");
        }
    }
}
