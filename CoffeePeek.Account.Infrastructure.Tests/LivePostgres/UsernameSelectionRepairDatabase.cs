using CoffeePeek.Account.Persistence.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Infrastructure.Tests.LivePostgres;

public sealed class UsernameSelectionRepairDatabase : AccountLiveDatabase
{
    protected override string Service => "accountnamerepair";
    protected override string PreFeatureMigration => "20261127124938_AddUsernameSelectionRequirement";

    protected override async Task SeedLegacyAsync(AccountDbContext db, CancellationToken ct)
    {
        foreach (var name in new[] { "LegacyGoogle", "LegacyApple", "LateLegacyGoogle", "LateLegacyApple", "NewGoogle", "NewApple", "BoundaryGoogle" })
        {
            var provider = name.EndsWith("Apple", StringComparison.Ordinal) ? "AppleProvider" : "GoogleProvider";
            var created = name.StartsWith("LateLegacy", StringComparison.Ordinal)
                ? new DateTime(2026, 11, 27, 13, 0, 0, DateTimeKind.Utc)
                : name.StartsWith("Legacy", StringComparison.Ordinal)
                ? new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc)
                : name.StartsWith("Boundary", StringComparison.Ordinal)
                    ? new DateTime(2026, 11, 27, 13, 48, 37, DateTimeKind.Utc)
                    : new DateTime(2026, 11, 28, 0, 0, 0, DateTimeKind.Utc);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Users"
                    ("Id", "Username", "Email", "PasswordHash", "EmailConfirmed", "OAuthProvider", "ProviderId",
                     "CreatedAtUtc", "IsBlocked", "IsSoftDelete", "SlugRevision", "AddedShopsCount", "CheckInCount",
                     "StatisticUpdatedAtUtc", "UsernameSelectionRequired")
                VALUES ({Guid.NewGuid()}, {name}, {name + "@example.com"}, '', true, {provider}, {"subject-" + name},
                        {created}, false, false, 0, 0, 0, {created}, true);
                """, ct);
        }
    }
}
