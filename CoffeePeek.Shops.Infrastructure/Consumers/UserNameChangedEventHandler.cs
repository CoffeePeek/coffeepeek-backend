using CoffeePeek.Contract.Events.Account;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Consumers;

public class UserNameChangedHandler(ShopsDbContext dbContext)
{
    public async Task Handle(UserNameChangedEvent message, CancellationToken cancellationToken = default)
    {
        // Events may arrive late or twice. The row also serializes two renames of one author until commit.
        var newer = await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "AuthorNameVersions" ("UserId", "ChangedAtUtc") VALUES ({message.UserId}, {message.ChangedAt.ToUniversalTime()})
            ON CONFLICT ("UserId") DO UPDATE SET "ChangedAtUtc" = EXCLUDED."ChangedAtUtc"
            WHERE "AuthorNameVersions"."ChangedAtUtc" < EXCLUDED."ChangedAtUtc"
            """, cancellationToken);
        if (newer == 0) return;
        await dbContext.CheckIns.Where(c => c.UserId == message.UserId && c.Username != message.NewUserName)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Username, message.NewUserName)
                .SetProperty(c => c.RowVersion, Guid.NewGuid()), cancellationToken);
    }
}
