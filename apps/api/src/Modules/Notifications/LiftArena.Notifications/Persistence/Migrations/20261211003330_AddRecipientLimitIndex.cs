using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Notifications.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRecipientLimitIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_email_messages_to_address_sent_at",
                schema: "notifications",
                table: "email_messages",
                columns: new[] { "to_address", "sent_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_email_messages_to_address_sent_at",
                schema: "notifications",
                table: "email_messages");
        }
    }
}
