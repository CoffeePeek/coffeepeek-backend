using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Persistence.Profiles;

public sealed class UserContributionStore(AccountDbContext db) : IUserContributionStore
{
    public async Task<bool> CreditAsync(UserContributionKind kind, Guid userId, Guid entityId, CancellationToken ct)
    {
        if (entityId == Guid.Empty) throw new ArgumentException("A nonempty entity ID is required.", nameof(entityId));
        var (checkIns, shops) = kind == UserContributionKind.CheckIn ? (1, 0) : (0, 1);
        // The ledger insert and the increment are one statement: a replay in a new envelope cannot count twice,
        // and the row lock of UPDATE keeps parallel increments of different entities.
        var changed = await db.Database.ExecuteSqlInterpolatedAsync($"""
            WITH credited AS (
                INSERT INTO "UserContributionCredits" ("Kind", "EntityId", "UserId", "CreatedAtUtc")
                SELECT {(int)kind}, {entityId}, "Id", {DateTime.UtcNow} FROM "Users" WHERE "Id" = {userId}
                ON CONFLICT ("Kind", "EntityId") DO NOTHING
                RETURNING "UserId"
            )
            UPDATE "Users" SET "CheckInCount" = "CheckInCount" + {checkIns}, "AddedShopsCount" = "AddedShopsCount" + {shops}
            WHERE "Id" IN (SELECT "UserId" FROM credited)
            """, ct);
        return changed > 0 || await db.Users.AnyAsync(x => x.Id == userId, ct);
    }
}
