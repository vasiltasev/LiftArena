using System;
using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Billing.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCardPurchases : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "stripe_price_key",
                schema: "billing",
                table: "plans",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "stripe_price_ref",
                schema: "billing",
                table: "plans",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "stripe_product_ref",
                schema: "billing",
                table: "plans",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "stripe_invoice_ref",
                schema: "billing",
                table: "payments",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "stripe_payment_intent_ref",
                schema: "billing",
                table: "payments",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "first_joining_fee_amount",
                schema: "billing",
                table: "member_plans",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "first_joining_fee_currency",
                schema: "billing",
                table: "member_plans",
                type: "character(3)",
                fixedLength: true,
                maxLength: 3,
                nullable: false,
                defaultValue: "");

            // Plans sold before card purchases: no joining fee pending, in the plan's own currency (Money needs one).
            migrationBuilder.Sql("UPDATE billing.member_plans SET first_joining_fee_currency = price_currency;");

            migrationBuilder.AddColumn<string>(
                name: "stripe_subscription_ref",
                schema: "billing",
                table: "member_plans",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "stripe_customers",
                schema: "billing",
                columns: table => new
                {
                    gym_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_ref = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stripe_customers", x => x.gym_user_id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_payments_stripe_invoice_ref_kind",
                schema: "billing",
                table: "payments",
                columns: new[] { "stripe_invoice_ref", "kind" },
                unique: true,
                filter: "stripe_invoice_ref IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_payments_stripe_payment_intent_ref_kind",
                schema: "billing",
                table: "payments",
                columns: new[] { "stripe_payment_intent_ref", "kind" },
                unique: true,
                filter: "stripe_payment_intent_ref IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_member_plans_stripe_subscription_ref",
                schema: "billing",
                table: "member_plans",
                column: "stripe_subscription_ref",
                unique: true,
                filter: "stripe_subscription_ref IS NOT NULL");

            migrationBuilder.EnableTenantIsolation("billing", "stripe_customers");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "stripe_customers",
                schema: "billing");

            migrationBuilder.DropIndex(
                name: "ix_payments_stripe_invoice_ref_kind",
                schema: "billing",
                table: "payments");

            migrationBuilder.DropIndex(
                name: "ix_payments_stripe_payment_intent_ref_kind",
                schema: "billing",
                table: "payments");

            migrationBuilder.DropIndex(
                name: "ix_member_plans_stripe_subscription_ref",
                schema: "billing",
                table: "member_plans");

            migrationBuilder.DropColumn(
                name: "stripe_price_key",
                schema: "billing",
                table: "plans");

            migrationBuilder.DropColumn(
                name: "stripe_price_ref",
                schema: "billing",
                table: "plans");

            migrationBuilder.DropColumn(
                name: "stripe_product_ref",
                schema: "billing",
                table: "plans");

            migrationBuilder.DropColumn(
                name: "stripe_invoice_ref",
                schema: "billing",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "stripe_payment_intent_ref",
                schema: "billing",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "first_joining_fee_amount",
                schema: "billing",
                table: "member_plans");

            migrationBuilder.DropColumn(
                name: "first_joining_fee_currency",
                schema: "billing",
                table: "member_plans");

            migrationBuilder.DropColumn(
                name: "stripe_subscription_ref",
                schema: "billing",
                table: "member_plans");
        }
    }
}
