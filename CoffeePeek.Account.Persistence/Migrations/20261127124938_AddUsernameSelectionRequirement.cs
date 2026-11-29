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

            // Existing accounts have already completed registration. New external
            // accounts opt into selection through User.CreateExternal instead.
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
