using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Tenancy.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddManualPaymentsOnly : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "manual_payments_only_at",
                schema: "tenancy",
                table: "gyms",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "manual_payments_only_at",
                schema: "tenancy",
                table: "gyms");
        }
    }
}
