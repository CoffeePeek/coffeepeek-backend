using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Account.Persistence.Repositories;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Queries;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Infrastructure.Tests.Persistence;

public sealed class RoasterPublicationActivityTests
{
    [Fact]
    public async Task PublicationDateNotCreditReceiptDefinesPeriod_AndAllTimeIncludesBoth()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var shops = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await using var account = new AccountDbContext(new DbContextOptionsBuilder<AccountDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var from = DateTime.SpecifyKind(new DateTime(2026, 10, 5), DateTimeKind.Utc); var to = from.AddDays(7);
        var older = new Roaster("Older roaster") { CreatedAtUtc = from.AddDays(-1) };
        var current = new Roaster("Published in period") { CreatedAtUtc = from.AddDays(1) };
        shops.Roasters.AddRange(older, current); await shops.SaveChangesAsync(ct);
        var user = Guid.NewGuid();
        // Both credits arrive now, long after their publication. A historical backfill must not move either publication.
        account.UserRoasterCredits.AddRange(new UserRoasterCredit(older.Id, user), new UserRoasterCredit(current.Id, user));
        await account.SaveChangesAsync(ct);
        var selected = await new AdminUserActivitySourceReader(shops).ReadAsync(from, to, ct);
        Assert.Equal(new[] { current.Id }, selected.PublishedRoasterIds);
        var count = await new AdminUserQueryRepository(account).GetRoasterActivityAsync(selected.PublishedRoasterIds, ct);
        Assert.Equal(1, count[user]);
        var all = await new AdminUserActivitySourceReader(shops).ReadAsync(null, DateTime.UtcNow.AddSeconds(1), ct);
        var lifetime = await new AdminUserQueryRepository(account).GetRoasterActivityAsync(all.PublishedRoasterIds, ct);
        Assert.Equal(2, lifetime[user]);
    }
}
