using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Billing.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RemoveSmsQuota : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "sms_monthly_quota",
                schema: "billing",
                table: "platform_plans");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "sms_monthly_quota",
                schema: "billing",
                table: "platform_plans",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }
    }
}
