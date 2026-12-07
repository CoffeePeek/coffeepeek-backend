using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeeShop.Moderation.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddModerationCoffeeWave : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CoffeeWave",
                table: "ModerationShops",
                type: "integer",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ModerationShops_CoffeeWave_Range",
                table: "ModerationShops",
                sql: "\"CoffeeWave\" IS NULL OR \"CoffeeWave\" BETWEEN 1 AND 4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ModerationShops_CoffeeWave_Range",
                table: "ModerationShops");

            migrationBuilder.DropColumn(
                name: "CoffeeWave",
                table: "ModerationShops");
        }
    }
}
