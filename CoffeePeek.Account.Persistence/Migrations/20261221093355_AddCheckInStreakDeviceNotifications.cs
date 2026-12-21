using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.Account.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCheckInStreakDeviceNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "StreakActivityDate",
                table: "PushDevices",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StreakActivityToken",
                table: "PushDevices",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "StreakClaimId",
                table: "PushDevices",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "StreakLanguage",
                table: "PushDevices",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StreakLastDay",
                table: "PushDevices",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StreakLastStage",
                table: "PushDevices",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "StreakNextAtUtc",
                table: "PushDevices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StreakPlatform",
                table: "PushDevices",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StreakStartToken",
                table: "PushDevices",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StreakStartedActivityDay",
                table: "PushDevices",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StreakTimeZone",
                table: "PushDevices",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PushDevices_StreakNextAtUtc",
                table: "PushDevices",
                column: "StreakNextAtUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PushDevices_StreakNextAtUtc",
                table: "PushDevices");

            migrationBuilder.DropColumn(
                name: "StreakActivityDate",
                table: "PushDevices");

            migrationBuilder.DropColumn(
                name: "StreakActivityToken",
                table: "PushDevices");

            migrationBuilder.DropColumn(
                name: "StreakClaimId",
                table: "PushDevices");

            migrationBuilder.DropColumn(
                name: "StreakLanguage",
                table: "PushDevices");

            migrationBuilder.DropColumn(
                name: "StreakLastDay",
                table: "PushDevices");

            migrationBuilder.DropColumn(
                name: "StreakLastStage",
                table: "PushDevices");

            migrationBuilder.DropColumn(
                name: "StreakNextAtUtc",
                table: "PushDevices");

            migrationBuilder.DropColumn(
                name: "StreakPlatform",
                table: "PushDevices");

            migrationBuilder.DropColumn(
                name: "StreakStartToken",
                table: "PushDevices");

            migrationBuilder.DropColumn(
                name: "StreakStartedActivityDay",
                table: "PushDevices");

            migrationBuilder.DropColumn(
                name: "StreakTimeZone",
                table: "PushDevices");
        }
    }
}
