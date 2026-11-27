using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class AttributionMigrationLiveTests
{
    [Fact]
    public async Task UpgradeAndDownPreserveExistingApplicationData()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        var ct = TestContext.Current.CancellationToken;
        var connection = await LivePostgresServer.CreateDatabaseAsync("attributionupgrade", ct);
        try
        {
            await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>().UseNpgsql(connection).Options);
            const string previous = "20261117135109_AddCheckInModeratorRemoval";
            await db.GetService<IMigrator>().MigrateAsync(previous, ct);
            var city = new City("Attribution upgrade sentinel");
            db.Cities.Add(city);
            await db.SaveChangesAsync(ct);
            await db.Database.MigrateAsync(ct);
            Assert.True(await db.Cities.AsNoTracking().AnyAsync(x => x.Id == city.Id, ct));
            Assert.False(db.Database.HasPendingModelChanges());
            await db.GetService<IMigrator>().MigrateAsync(previous, ct);
            Assert.True(await db.Cities.AsNoTracking().AnyAsync(x => x.Id == city.Id, ct));
            await db.Database.MigrateAsync(ct);
            Assert.True(await db.Cities.AsNoTracking().AnyAsync(x => x.Id == city.Id, ct));
        }
        finally { await LivePostgresServer.DropDatabaseAsync(connection); }
    }
}
