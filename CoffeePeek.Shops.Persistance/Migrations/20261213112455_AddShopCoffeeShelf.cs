using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.Shops.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddShopCoffeeShelf : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ShopCoffeeShelfItems",
                columns: table => new
                {
                    ShopId = table.Column<Guid>(type: "uuid", nullable: false),
                    CoffeeProductId = table.Column<Guid>(type: "uuid", nullable: false),
                    WeightGrams = table.Column<int>(type: "integer", nullable: false),
                    IsAvailable = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShopCoffeeShelfItems", x => new { x.ShopId, x.CoffeeProductId, x.WeightGrams });
                    table.CheckConstraint("CK_ShopCoffeeShelfItems_Weight", "\"WeightGrams\" BETWEEN 1 AND 100000");
                    table.ForeignKey(
                        name: "FK_ShopCoffeeShelfItems_CoffeeProducts_CoffeeProductId",
                        column: x => x.CoffeeProductId,
                        principalTable: "CoffeeProducts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ShopCoffeeShelfItems_Shops_ShopId",
                        column: x => x.ShopId,
                        principalTable: "Shops",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ShopCoffeeShelfItems_CoffeeProductId",
                table: "ShopCoffeeShelfItems",
                column: "CoffeeProductId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ShopCoffeeShelfItems");
        }
    }
}
