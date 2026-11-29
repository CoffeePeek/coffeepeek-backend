using CoffeePeek.Account.Persistence.Configuration;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CoffeePeek.Account.Persistence.Migrations;

[DbContext(typeof(AccountDbContext))]
[Migration("20261129100000_KeepUsernameSelectionForNewRegistrations")]
public sealed class KeepUsernameSelectionForNewRegistrations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Repair the legacy cohort affected by the original selection backfill.
        // CI/CD run 46006140581 applied the original migration at this UTC time,
        // with account writers already stopped. The migration file's earlier
        // creation time is not the rollout boundary. Never use this repair's date.
        migrationBuilder.Sql("""
            UPDATE "Users"
            SET "UsernameSelectionRequired" = FALSE
            WHERE "UsernameSelectionRequired"
              AND "CreatedAtUtc" < TIMESTAMPTZ '2026-11-27 13:48:37+00'
              AND lower("OAuthProvider") IN ('googleprovider', 'appleprovider', 'google', 'apple')
              AND coalesce("ProviderId", '') <> ''
              AND coalesce("PasswordHash", '') = ''
              AND "UsernameChangedAtUtc" IS NULL
              AND cardinality("UsernameChangeHistoryUtc") = 0;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // A rollback must not re-open completed registration for existing users.
    }
}
