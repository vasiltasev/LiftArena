using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Tenancy.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FlexibleOpeningHours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "pk_location_hours",
                schema: "tenancy",
                table: "location_hours");

            migrationBuilder.DropCheckConstraint(
                name: "ck_location_hours_opens_before_closes",
                schema: "tenancy",
                table: "location_hours");

            migrationBuilder.AddPrimaryKey(
                name: "pk_location_hours",
                schema: "tenancy",
                table: "location_hours",
                columns: new[] { "location_id", "day_of_week", "opens_time_local" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "pk_location_hours",
                schema: "tenancy",
                table: "location_hours");

            migrationBuilder.AddPrimaryKey(
                name: "pk_location_hours",
                schema: "tenancy",
                table: "location_hours",
                columns: new[] { "location_id", "day_of_week" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_location_hours_opens_before_closes",
                schema: "tenancy",
                table: "location_hours",
                sql: "opens_time_local < closes_time_local");
        }
    }
}
