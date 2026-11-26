using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.Account.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNotificationCityAudience : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CityId",
                table: "PushNotifications",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CityId",
                table: "NotificationPreferences",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_NotificationPreferences_CityId_UserId",
                table: "NotificationPreferences",
                columns: new[] { "CityId", "UserId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_NotificationPreferences_CityId_UserId",
                table: "NotificationPreferences");

            migrationBuilder.DropColumn(
                name: "CityId",
                table: "PushNotifications");

            migrationBuilder.DropColumn(
                name: "CityId",
                table: "NotificationPreferences");
        }
    }
}
