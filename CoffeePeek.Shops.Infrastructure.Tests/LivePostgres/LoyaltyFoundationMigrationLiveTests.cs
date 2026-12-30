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

    [Fact]
    public async Task GuestVisitsKeepExistingProgramsAndStartedCardsWithTheApprovedDefaults()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        var ct = TestContext.Current.CancellationToken;
        var connection = await LivePostgresServer.CreateDatabaseAsync("loyaltyvisits", ct);
        try
        {
            await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>().UseNpgsql(connection).Options);
            await db.GetService<IMigrator>().MigrateAsync("20261224172000_UseSingleMenuUpdatedDate", ct);
            Guid business = Guid.NewGuid(), program = Guid.NewGuid(), rule = Guid.NewGuid(), card = Guid.NewGuid(), drink = Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "LoyaltyBusinesses" ("Id", "OwnerUserId", "Name", "CreatedAtUtc") VALUES ({business}, {Guid.NewGuid()}, 'Existing', now());
                INSERT INTO "LoyaltyPrograms" ("BusinessId", "Id", "Name", "CreatedAtUtc", "Status", "Revision") VALUES ({business}, {program}, 'Existing', now(), 0, 0);
                INSERT INTO "LoyaltyProgramDrafts" ("BusinessId", "ProgramId", "Name", "Threshold", "EligibleDrinkIds", "RewardDrinkIds", "PointIds", "DiscountedAccrual", "RewardValidityDays")
                    VALUES ({business}, {program}, 'Existing', 6, ARRAY[{drink}], ARRAY[{drink}], ARRAY[{drink}], false, 90);
                INSERT INTO "LoyaltyRuleVersions" ("BusinessId", "Id", "ProgramId", "Number", "Threshold", "EligibleDrinkIds", "RewardDrinkIds", "DiscountedAccrual", "RewardValidityDays", "CreatedAtUtc")
                    VALUES ({business}, {rule}, {program}, 1, 6, ARRAY[{drink}], ARRAY[{drink}], false, 90, now());
                INSERT INTO "LoyaltyMemberships" ("BusinessId", "Id", "ProgramId", "UserId", "RuleVersionId", "Threshold", "CreatedAtUtc", "Progress", "Revision")
                    VALUES ({business}, {card}, {program}, {Guid.NewGuid()}, {rule}, 6, now(), 4, 0);
                """, ct);
            await db.Database.MigrateAsync(ct);

            var terms = await db.Set<LoyaltyRuleVersion>().AsNoTracking().SingleAsync(ct);
            Assert.Equal((LoyaltyBenefitKind.FreeDrink, null, 3, true, null),
                (terms.BenefitKind, terms.DiscountPercent, terms.StampIntervalHours, terms.PrintedQrStamps, terms.StampValidityDays));
            Assert.Equal(terms.StampIntervalHours, (await db.Set<LoyaltyProgramDraft>().AsNoTracking().SingleAsync(ct)).StampIntervalHours);
            Assert.Equal(4, (await db.Set<LoyaltyMembership>().AsNoTracking().SingleAsync(ct)).Progress);
        }
        finally
        {
            await LivePostgresServer.DropDatabaseAsync(connection);
        }
    }
}
