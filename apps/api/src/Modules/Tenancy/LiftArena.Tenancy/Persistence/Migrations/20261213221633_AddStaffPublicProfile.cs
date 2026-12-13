using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Tenancy.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStaffPublicProfile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "bio",
                schema: "tenancy",
                table: "staff_profiles",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_bookable",
                schema: "tenancy",
                table: "staff_profiles",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "specialties",
                schema: "tenancy",
                table: "staff_profiles",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]"); // existing profiles get no specialties
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "bio",
                schema: "tenancy",
                table: "staff_profiles");

            migrationBuilder.DropColumn(
                name: "is_bookable",
                schema: "tenancy",
                table: "staff_profiles");

            migrationBuilder.DropColumn(
                name: "specialties",
                schema: "tenancy",
                table: "staff_profiles");
        }
    }
}
