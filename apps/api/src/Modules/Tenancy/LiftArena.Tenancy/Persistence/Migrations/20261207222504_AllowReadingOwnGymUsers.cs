using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Tenancy.Persistence.Migrations
{
    /// <summary>
    /// Hand-written (no model change): lets a person read their own gym presences and roles across gyms (/me/gyms)
    /// without a gym selected. Read-only and limited to app.current_user_id; tenant isolation still governs everything
    /// else, including all writes (ADR 0002).
    /// </summary>
    public partial class AllowReadingOwnGymUsers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AllowReadingOwnRows("tenancy", "gym_users", $"user_id = {TenantMigrations.CurrentUser}");

            // Roles have no user_id; they belong to my gym_users rows (that subquery is itself limited by the policy above).
            migrationBuilder.AllowReadingOwnRows(
                "tenancy",
                "gym_user_roles",
                $"gym_user_id IN (SELECT id FROM tenancy.gym_users WHERE user_id = {TenantMigrations.CurrentUser})");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DisallowReadingOwnRows("tenancy", "gym_user_roles");
            migrationBuilder.DisallowReadingOwnRows("tenancy", "gym_users");
        }
    }
}
