using System;
using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Billing.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPromoCodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "promo_code_id",
                schema: "billing",
                table: "member_plans",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "promo_codes",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    percent_off = table.Column<int>(type: "integer", nullable: true),
                    duration = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    duration_months = table.Column<int>(type: "integer", nullable: true),
                    max_redemptions = table.Column<int>(type: "integer", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    stripe_coupon_ref = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    amount_off_amount = table.Column<long>(type: "bigint", nullable: false),
                    amount_off_currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_promo_codes", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "promo_code_plans",
                schema: "billing",
                columns: table => new
                {
                    promo_code_id = table.Column<Guid>(type: "uuid", nullable: false),
                    plan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_promo_code_plans", x => new { x.promo_code_id, x.plan_id });
                    table.ForeignKey(
                        name: "fk_promo_code_plans_plans_plan_id",
                        column: x => x.plan_id,
                        principalSchema: "billing",
                        principalTable: "plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_promo_code_plans_promo_codes_promo_code_id",
                        column: x => x.promo_code_id,
                        principalSchema: "billing",
                        principalTable: "promo_codes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_member_plans_promo_code_id",
                schema: "billing",
                table: "member_plans",
                column: "promo_code_id",
                filter: "promo_code_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_promo_code_plans_plan_id",
                schema: "billing",
                table: "promo_code_plans",
                column: "plan_id");

            migrationBuilder.CreateIndex(
                name: "ix_promo_codes_gym_id_code",
                schema: "billing",
                table: "promo_codes",
                columns: new[] { "gym_id", "code" },
                unique: true);

            migrationBuilder.EnableTenantIsolation("billing", "promo_codes");
            migrationBuilder.EnableTenantIsolation("billing", "promo_code_plans");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "promo_code_plans",
                schema: "billing");

            migrationBuilder.DropTable(
                name: "promo_codes",
                schema: "billing");

            migrationBuilder.DropIndex(
                name: "ix_member_plans_promo_code_id",
                schema: "billing",
                table: "member_plans");

            migrationBuilder.DropColumn(
                name: "promo_code_id",
                schema: "billing",
                table: "member_plans");
        }
    }
}
