using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.Shops.Persistance.Migrations;

/// <summary>Retires the EF model mapping without deleting historical device or scoring data.</summary>
public partial class RetireCheckInLocationAndLeaderboard : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Previous migrations own the historical columns. They are intentionally retained in PostgreSQL,
        // but the application no longer collects, reads, validates or writes device-location proof.
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The archived columns were never dropped, so an application rollback requires no DDL.
    }
}
