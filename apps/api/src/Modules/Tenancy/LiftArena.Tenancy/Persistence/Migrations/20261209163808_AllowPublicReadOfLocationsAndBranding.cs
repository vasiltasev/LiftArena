using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Tenancy.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AllowPublicReadOfLocationsAndBranding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Gym search (#27) reads open locations and logos across gyms: public data, shown on every gym page.
            migrationBuilder.AllowPublicRead("tenancy", "locations", "is_active");
            migrationBuilder.AllowPublicRead("tenancy", "gym_brandings");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DisallowPublicRead("tenancy", "gym_brandings");
            migrationBuilder.DisallowPublicRead("tenancy", "locations");
        }
    }
}
