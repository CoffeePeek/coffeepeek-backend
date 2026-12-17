using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeeShop.Moderation.Persistence.Migrations;

public partial class RetireCheckInLeaderboardDecisions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Historical geo-snapshot and manual eligibility columns are retained, but no longer mapped or used by the application.
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // No physical schema was removed, so restoring the prior application requires no DDL.
    }
}
