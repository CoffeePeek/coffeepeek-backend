using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.Shops.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddLoyaltyStampJournal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_LoyaltyVisits_BusinessId_PointId",
                table: "LoyaltyVisits");

            migrationBuilder.AddColumn<DateTime>(
                name: "RepeatAttemptAtUtc",
                table: "LoyaltyVisits",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyVisits_BusinessId_PointId_CreatedAtUtc_Id",
                table: "LoyaltyVisits",
                columns: new[] { "BusinessId", "PointId", "CreatedAtUtc", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_LoyaltyVisits_BusinessId_PointId_CreatedAtUtc_Id",
                table: "LoyaltyVisits");

            migrationBuilder.DropColumn(
                name: "RepeatAttemptAtUtc",
                table: "LoyaltyVisits");

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyVisits_BusinessId_PointId",
                table: "LoyaltyVisits",
                columns: new[] { "BusinessId", "PointId" });
        }
    }
}
