using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CoffeePeek.Shops.Persistance.Migrations;

[DbContext(typeof(ShopsDbContext))]
[Migration("20261215140000_AddOwnerShopMenuDrinkOrder")]
public sealed class AddOwnerShopMenuDrinkOrder : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<Guid[]>(
            name: "OrderedDrinkIds",
            table: "ShopMenus",
            type: "uuid[]",
            nullable: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(name: "OrderedDrinkIds", table: "ShopMenus");
}
