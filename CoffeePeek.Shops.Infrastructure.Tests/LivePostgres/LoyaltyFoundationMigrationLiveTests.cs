using CoffeePeek.Shops.Domain.Aggregates.CoffeeProductAggregate;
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
    private const string Previous = "20261213165759_ShopCoffeeShelfChangeReceipts";

    private const string Foundation = "20261214100000_AddLoyaltyFoundation";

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
            var roaster = new Roaster("Before loyalty roaster");
            roaster.SetPublicSlug("before-loyalty-roaster");
            var product = new CoffeeProduct(roaster.Id, new("Test coffee", null, "roasted_beans", "whole_beans",
                "unknown", null, null, null, null, null, [], [], [], []));
            product.SetPublicSlug("before-loyalty-coffee");
            var item = new ShopCoffeeShelfItem(shop.Id, product.Id, 250, true);
            var receipt = new ShopCoffeeShelfChangeReceipt(Guid.NewGuid(), shop.Id, Guid.NewGuid(), null, DateTime.UtcNow);
            db.AddRange(city, shop, roaster, product, item, receipt);
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
            await migrator.MigrateAsync(Foundation, ct);
            Assert.False(db.Database.HasPendingModelChanges());
            Assert.Equal("Preserved shop", (await db.Shops.SingleAsync(x => x.Id == shop.Id, ct)).Name);

            Assert.Contains(Foundation, await db.Database.GetAppliedMigrationsAsync(ct));
            await AssertShelfPreservedAsync();
            var business = new LoyaltyBusiness(Guid.NewGuid(), "Synthetic", DateTime.UtcNow);
            db.Add(business);
            await db.SaveChangesAsync(ct);
            var rollback = migrator.GenerateScript(Foundation, Previous, MigrationsSqlGenerationOptions.NoTransactions);
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(rollback, ct));
            Assert.Contains("Loyalty data exists", error.MessageText);
            Assert.Equal(business.Id, (await db.Set<LoyaltyBusiness>().SingleAsync(ct)).Id);
            Assert.Contains(Foundation, await db.Database.GetAppliedMigrationsAsync(ct));

            db.Remove(business);
            await db.SaveChangesAsync(ct);
            await migrator.MigrateAsync(Previous, ct);
            Assert.DoesNotContain(Foundation, await db.Database.GetAppliedMigrationsAsync(ct));
            await AssertShelfPreservedAsync();
            await db.Database.MigrateAsync(ct);
            await AssertShelfPreservedAsync();
            Assert.Empty(await db.Set<LoyaltyBusiness>().ToArrayAsync(ct));
            Assert.Equal("Preserved shop", (await db.Shops.SingleAsync(x => x.Id == shop.Id, ct)).Name);
            Assert.False(db.Database.HasPendingModelChanges());

            async Task AssertShelfPreservedAsync()
            {
                var stored = await db.ShopCoffeeShelfItems.AsNoTracking().SingleAsync(ct);
                Assert.Equal(shop.Id, stored.ShopId);
                Assert.Equal(product.Id, stored.CoffeeProductId);
                Assert.Equal(250, stored.WeightGrams);
                Assert.True(stored.IsAvailable);
                var outcome = await db.ShopCoffeeShelfChangeReceipts.AsNoTracking().SingleAsync(ct);
                Assert.Equal(receipt.RequestId, outcome.RequestId);
                Assert.Equal(shop.Id, outcome.ShopId);
            }
        }
        finally
        {
            await LivePostgresServer.DropDatabaseAsync(connection);
        }
    }
}
