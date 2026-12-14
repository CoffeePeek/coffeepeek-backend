using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.Account.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNewsletterPreference : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "NewsletterOptIn",
                table: "Users",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "NewsletterPreferenceRevision",
                table: "Users",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NewsletterPreferenceUpdatedAtUtc",
                table: "Users",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NewsletterOptIn",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "NewsletterPreferenceRevision",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "NewsletterPreferenceUpdatedAtUtc",
                table: "Users");
        }
    }
}
