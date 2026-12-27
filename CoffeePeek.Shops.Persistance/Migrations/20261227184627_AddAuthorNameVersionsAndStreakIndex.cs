using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.Shops.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddAuthorNameVersionsAndStreakIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AuthorNameVersions",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChangedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuthorNameVersions", x => x.UserId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CheckIns_UserId_CreatedAtUtc",
                table: "CheckIns",
                columns: new[] { "UserId", "CreatedAtUtc" },
                filter: "\"DeletedAtUtc\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuthorNameVersions");

            migrationBuilder.DropIndex(
                name: "IX_CheckIns_UserId_CreatedAtUtc",
                table: "CheckIns");
        }
    }
}
