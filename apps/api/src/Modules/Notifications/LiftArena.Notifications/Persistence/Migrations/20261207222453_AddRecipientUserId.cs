using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Notifications.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRecipientUserId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "recipient_user_id",
                schema: "notifications",
                table: "email_messages",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_email_messages_recipient_user_id",
                schema: "notifications",
                table: "email_messages",
                column: "recipient_user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_email_messages_recipient_user_id",
                schema: "notifications",
                table: "email_messages");

            migrationBuilder.DropColumn(
                name: "recipient_user_id",
                schema: "notifications",
                table: "email_messages");
        }
    }
}
