using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Sales.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCardOnFileSales : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "card_charge_ref",
                schema: "sales",
                table: "sales",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "card_charge_ref",
                schema: "sales",
                table: "sales");
        }
    }
}
