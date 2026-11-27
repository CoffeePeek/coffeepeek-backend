using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.Account.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUsernameSelectionRequirement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "UsernameSelectionRequired",
                table: "Users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Only require confirmation; never rewrite names, addresses or rename history.
            // Historical OAuth names without recorded edits may already be intentional:
            // confirming the existing value completes selection without changing it.
            migrationBuilder.Sql("""
                UPDATE "Users"
                SET "UsernameSelectionRequired" = TRUE
                WHERE lower("OAuthProvider") IN ('googleprovider', 'appleprovider', 'google', 'apple')
                  AND coalesce("ProviderId", '') <> ''
                  AND coalesce("PasswordHash", '') = ''
                  AND "UsernameChangedAtUtc" IS NULL
                  AND cardinality("UsernameChangeHistoryUtc") = 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "UsernameSelectionRequired",
                table: "Users");
        }
    }
}
