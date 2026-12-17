using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.Account.Persistence.Migrations;

public partial class RetireActivityLeaderboard : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The historical ActivityScores table is retained for archival and rollback; runtime scoring is retired.
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // No physical schema was removed, so restoring the prior application requires no DDL.
    }
}
