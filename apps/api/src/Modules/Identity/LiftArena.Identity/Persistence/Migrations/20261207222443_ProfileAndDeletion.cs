using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LiftArena.Identity.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProfileAndDeletion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "profile_photo_url",
                schema: "identity",
                table: "users");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "deleted_at",
                schema: "identity",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "profile_photo_blob",
                schema: "identity",
                table: "users",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "deleted_at",
                schema: "identity",
                table: "users");

            migrationBuilder.DropColumn(
                name: "profile_photo_blob",
                schema: "identity",
                table: "users");

            migrationBuilder.AddColumn<string>(
                name: "profile_photo_url",
                schema: "identity",
                table: "users",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);
        }
    }
}
