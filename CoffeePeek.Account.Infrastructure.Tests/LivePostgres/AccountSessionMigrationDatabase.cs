using CoffeePeek.Account.Persistence.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Infrastructure.Tests.LivePostgres;

public sealed class AccountSessionMigrationDatabase : AccountLiveDatabase
{
    protected override string Service => "accountsessionbackfill";
    protected override string PreFeatureMigration => "20261026072407_AddActivityLeaderboard";

    protected override async Task SeedLegacyAsync(AccountDbContext db, CancellationToken ct)
    {
        var userId = Guid.NewGuid();
        var registeredAt = DateTime.UtcNow.AddDays(-101);
        // Seed the historical schema directly so later EF model additions do not change this fixture.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Users"
                ("Id", "Username", "Email", "PasswordHash", "EmailConfirmed", "OAuthProvider", "ProviderId",
                 "CreatedAtUtc", "IsBlocked", "IsSoftDelete", "SlugRevision", "AddedShopsCount", "CheckInCount", "StatisticUpdatedAtUtc")
            VALUES ({userId}, 'LegacySession', 'legacy-session@example.com', '', true, 'Google', 'legacy-session',
                    {registeredAt}, false, false, 0, 0, 0, {registeredAt})
            """, ct);
        foreach (var (value, daysAgo, revoked) in new[]
                 {
                     ("legacy-active", 2, false),
                     ("legacy-expired", 100, false),
                     ("legacy-revoked", 2, true)
                 })
        {
            var id = Guid.NewGuid();
            var created = DateTime.UtcNow.AddDays(-daysAgo);
            var expiry = created.AddDays(7);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "RefreshTokens"
                    ("Id", "UserId", "Token", "DeviceName", "IpAddress", "CreatedAtUtc", "ExpiryDate", "IsRevoked")
                VALUES ({id}, {userId}, {value}, 'legacy-device', '127.0.0.1', {created}, {expiry}, {revoked})
                """, ct);
        }
    }
}
