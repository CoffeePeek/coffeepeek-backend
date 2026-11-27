using CoffeePeek.Account.Persistence.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Infrastructure.Tests.LivePostgres;

public sealed class UsernameSelectionMigrationDatabase : AccountLiveDatabase
{
    protected override string Service => "accountnameselection";
    protected override string PreFeatureMigration => "20261126164409_AddNotificationCityAudience";

    protected override async Task SeedLegacyAsync(AccountDbContext db, CancellationToken ct)
    {
        foreach (var name in new[] { "LegacyGoogle", "LegacyApple", "ManualOAuth", "PasswordLinked", "Basic" })
        {
            var provider = name == "Basic" ? null : name == "LegacyApple" ? "AppleProvider" : "GoogleProvider";
            var password = name is "Basic" or "PasswordLinked" ? "test-hash" : "";
            var id = Guid.NewGuid();
            var now = DateTime.UtcNow;
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Users"
                    ("Id", "Username", "Email", "PasswordHash", "EmailConfirmed", "OAuthProvider", "ProviderId",
                     "CreatedAtUtc", "IsBlocked", "IsSoftDelete", "SlugRevision", "AddedShopsCount", "CheckInCount", "StatisticUpdatedAtUtc")
                VALUES ({id}, {name}, {name + "@example.com"}, {password}, true, {provider}, {"subject-" + name},
                        {now}, false, false, 0, 0, 0, {now});
                """, ct);
            if (name == "ManualOAuth") await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE "Users" SET "UsernameChangedAtUtc" = {now}, "UsernameChangeHistoryUtc" = ARRAY[{now}]
                WHERE "Id" = {id};
                """, ct);
        }
    }
}
