using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.Shops.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class UseSingleMenuUpdatedDate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Keep a public date for menus that only ever stored the capture date.
            migrationBuilder.Sql("""
                UPDATE "ShopMenus" SET "UpdatedAtUtc" = "CapturedAtUtc"
                WHERE "UpdatedAtUtc" IS NULL AND "CapturedAtUtc" IS NOT NULL;
                """);

            // The unused, nullable CapturedAtUtc column stays: dropping production data needs its own approved cleanup.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // CapturedAtUtc was never removed, so there is nothing to restore.
        }
    }
}
