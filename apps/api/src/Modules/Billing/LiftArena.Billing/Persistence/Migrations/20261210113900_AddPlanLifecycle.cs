using System;
using LiftArena.SharedKernel.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Billing.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPlanLifecycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "commitment_overridden_at",
                schema: "billing",
                table: "member_plans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "commitment_overridden_by_gym_user_id",
                schema: "billing",
                table: "member_plans",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "commitment_override_reason",
                schema: "billing",
                table: "member_plans",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "frozen_from",
                schema: "billing",
                table: "member_plans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "frozen_until",
                schema: "billing",
                table: "member_plans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "membership_freezes",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    member_plan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    starts_on = table.Column<DateOnly>(type: "date", nullable: false),
                    ends_on = table.Column<DateOnly>(type: "date", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    requested_by_gym_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_membership_freezes", x => x.id);
                    table.ForeignKey(
                        name: "fk_membership_freezes_member_plans_member_plan_id",
                        column: x => x.member_plan_id,
                        principalSchema: "billing",
                        principalTable: "member_plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payment_refunds",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    gym_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    refunded_by_gym_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stripe_refund_ref = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    refunded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    amount_amount = table.Column<long>(type: "bigint", nullable: false),
                    amount_currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_refunds", x => x.id);
                    table.ForeignKey(
                        name: "fk_payment_refunds_payments_payment_id",
                        column: x => x.payment_id,
                        principalSchema: "billing",
                        principalTable: "payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_membership_freezes_member_plan_id",
                schema: "billing",
                table: "membership_freezes",
                column: "member_plan_id");

            migrationBuilder.CreateIndex(
                name: "ix_payment_refunds_payment_id",
                schema: "billing",
                table: "payment_refunds",
                column: "payment_id");

            migrationBuilder.EnableTenantIsolation("billing", "membership_freezes");
            migrationBuilder.EnableTenantIsolation("billing", "payment_refunds");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "membership_freezes",
                schema: "billing");

            migrationBuilder.DropTable(
                name: "payment_refunds",
                schema: "billing");

            migrationBuilder.DropColumn(
                name: "commitment_overridden_at",
                schema: "billing",
                table: "member_plans");

            migrationBuilder.DropColumn(
                name: "commitment_overridden_by_gym_user_id",
                schema: "billing",
                table: "member_plans");

            migrationBuilder.DropColumn(
                name: "commitment_override_reason",
                schema: "billing",
                table: "member_plans");

            migrationBuilder.DropColumn(
                name: "frozen_from",
                schema: "billing",
                table: "member_plans");

            migrationBuilder.DropColumn(
                name: "frozen_until",
                schema: "billing",
                table: "member_plans");
        }
    }
}
