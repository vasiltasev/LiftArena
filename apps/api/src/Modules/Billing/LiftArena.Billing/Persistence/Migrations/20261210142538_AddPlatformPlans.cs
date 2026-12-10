using System;
using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Billing.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPlatformPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "platform_plans",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    max_locations = table.Column<int>(type: "integer", nullable: true),
                    max_active_members = table.Column<int>(type: "integer", nullable: true),
                    sms_monthly_quota = table.Column<int>(type: "integer", nullable: false),
                    analytics_level = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    stripe_product_ref = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    stripe_monthly_price_ref = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    stripe_yearly_price_ref = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    monthly_price_amount = table.Column<long>(type: "bigint", nullable: false),
                    monthly_price_currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    yearly_price_amount = table.Column<long>(type: "bigint", nullable: false),
                    yearly_price_currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_platform_plans", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "gym_subscriptions",
                schema: "billing",
                columns: table => new
                {
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    platform_plan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    interval = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    provider = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    stripe_customer_ref = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    stripe_subscription_ref = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    current_period_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancel_at_period_end = table.Column<bool>(type: "boolean", nullable: false),
                    paid_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_gym_subscriptions", x => x.gym_id);
                    table.ForeignKey(
                        name: "fk_gym_subscriptions_platform_plans_platform_plan_id",
                        column: x => x.platform_plan_id,
                        principalSchema: "billing",
                        principalTable: "platform_plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_gym_subscriptions_platform_plan_id",
                schema: "billing",
                table: "gym_subscriptions",
                column: "platform_plan_id");

            migrationBuilder.CreateIndex(
                name: "ix_gym_subscriptions_stripe_subscription_ref",
                schema: "billing",
                table: "gym_subscriptions",
                column: "stripe_subscription_ref",
                unique: true,
                filter: "stripe_subscription_ref IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_platform_plans_code",
                schema: "billing",
                table: "platform_plans",
                column: "code",
                unique: true);

            migrationBuilder.EnableTenantIsolation("billing", "gym_subscriptions");

            // The three plans (CLAUDE.md "Platform plans"), in MKD minor units; a year costs ten months (two months free).
            // Limits live in this table and are read by code, never written as ifs per plan. Null = unlimited.
            migrationBuilder.Sql("""
                INSERT INTO billing.platform_plans
                    (id, code, name, monthly_price_amount, monthly_price_currency, yearly_price_amount, yearly_price_currency,
                     max_locations, max_active_members, sms_monthly_quota, analytics_level, sort_order, is_active, created_at, updated_at)
                VALUES
                    ('01930000-0000-7000-8000-000000000001', 'starter',  'Starter',  199000, 'MKD', 1990000, 'MKD', 1,    200,  0,    'Basic', 1, true, now(), now()),
                    ('01930000-0000-7000-8000-000000000002', 'pro',      'Pro',      399000, 'MKD', 3990000, 'MKD', 3,    1000, 300,  'Full',  2, true, now(), now()),
                    ('01930000-0000-7000-8000-000000000003', 'business', 'Business', 799000, 'MKD', 7990000, 'MKD', NULL, NULL, 1000, 'Full',  3, true, now(), now());
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "gym_subscriptions",
                schema: "billing");

            migrationBuilder.DropTable(
                name: "platform_plans",
                schema: "billing");
        }
    }
}
