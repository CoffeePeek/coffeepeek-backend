using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class LoyaltyFoundationMigrationLiveTests
{
    private const string Previous = "20261210074215_AddCoffeeCutoutProjection";

    [Fact]
    public async Task UpgradePreservesExistingShopAndPopulatedRollbackIsRejectedButEmptyRollbackWorks()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        var ct = TestContext.Current.CancellationToken;
        var connection = await LivePostgresServer.CreateDatabaseAsync("loyaltyupgrade", ct);
        try
        {
            await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>().UseNpgsql(connection).Options);
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync(Previous, ct);
            var city = new City("Before loyalty");
            var shop = ShopsLiveDatabase.NewShop("Preserved shop", city.Id);
            db.AddRange(city, shop);
            await db.SaveChangesAsync(ct);
            await db.Database.MigrateAsync(ct);
            Assert.False(db.Database.HasPendingModelChanges());
            Assert.Equal("Preserved shop", (await db.Shops.SingleAsync(x => x.Id == shop.Id, ct)).Name);

            var migration = (await db.Database.GetAppliedMigrationsAsync(ct)).Last();
            Assert.Contains(await db.Database.GetAppliedMigrationsAsync(ct), x => x.EndsWith("AddLoyaltyFoundation"));
            var business = new LoyaltyBusiness(Guid.NewGuid(), "Synthetic", DateTime.UtcNow);
            db.Add(business);
            await db.SaveChangesAsync(ct);
            var rollback = migrator.GenerateScript(migration, Previous, MigrationsSqlGenerationOptions.NoTransactions);
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(rollback, ct));
            Assert.Contains("Loyalty data exists", error.MessageText);
            Assert.Equal(business.Id, (await db.Set<LoyaltyBusiness>().SingleAsync(ct)).Id);
            Assert.Contains(migration, await db.Database.GetAppliedMigrationsAsync(ct));

            db.Remove(business);
            await db.SaveChangesAsync(ct);
            await migrator.MigrateAsync(Previous, ct);
            Assert.DoesNotContain(migration, await db.Database.GetAppliedMigrationsAsync(ct));
            await db.Database.MigrateAsync(ct);
            Assert.Empty(await db.Set<LoyaltyBusiness>().ToArrayAsync(ct));
            Assert.Equal("Preserved shop", (await db.Shops.SingleAsync(x => x.Id == shop.Id, ct)).Name);
            Assert.False(db.Database.HasPendingModelChanges());
        }
        finally
        {
            await LivePostgresServer.DropDatabaseAsync(connection);
        }
    }
}
