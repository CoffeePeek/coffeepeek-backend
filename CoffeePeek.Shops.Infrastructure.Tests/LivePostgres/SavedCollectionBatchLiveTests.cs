using CoffeePeek.Shops.Application.Features.Discovery;
using CoffeePeek.Shops.Application.PublicAddresses;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Entities;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Discovery;
using CoffeePeek.Shops.Persistance.PublicAddresses;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;
using Wolverine;
using FavoriteCollectionSelection = CoffeePeek.Contract.Dtos.Discovery.FavoriteCollectionSelection;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class SavedCollectionBatchLiveTests
{
    [Fact]
    public async Task SelectionReadsStayConstantAndAHiddenShopCanBeRetained()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        var ct = TestContext.Current.CancellationToken;
        var connection = await LivePostgresServer.CreateDatabaseAsync("collectionbatch", ct);
        try
        {
            using var probe = new ReadPerformanceCommandProbe();
            var options = new DbContextOptionsBuilder<ShopsDbContext>().UseNpgsql(connection).AddInterceptors(probe).Options;
            await using var db = new ShopsDbContext(options, Options.Create(new PublicAddressOptions { Enabled = true }));
            await db.Database.MigrateAsync(ct);

            var city = new City("Batch city");
            var shop = new CoffeeShop(null, "Batch shop", null, PriceRange.Moderate, Guid.NewGuid());
            shop.SetPublicSlug("batch-shop");
            shop.SetLocation(city.Id, "Batch street", 53.9m, 27.56m);
            db.AddRange(city, shop);
            var roasters = Enumerable.Range(1, 120).Select(index => new Roaster($"Roaster {index}")).ToArray();
            for (var index = 0; index < roasters.Length; index++) roasters[index].SetPublicSlug($"roaster-{index + 1}");
            db.Roasters.AddRange(roasters);
            await db.SaveChangesAsync(ct);

            var shopItem = new FavoriteCollectionSelection { Kind = "coffee_shop", Slug = shop.PublicSlug! };
            var roasterItems = roasters.Select(roaster => new FavoriteCollectionSelection
                { Kind = "roaster", Slug = roaster.PublicSlug! }).ToArray();
            var missing = new FavoriteCollectionSelection { Kind = "roaster", Slug = "missing-roaster" };
            var owner = Guid.NewGuid();
            var store = new SavedCollectionsStore(db, new PublicAddressService(db),
                Mock.Of<ICollectionCoverStore>(), Mock.Of<IMessageBus>());
            await using var transaction = await db.Database.BeginTransactionAsync(ct);

            // A missing slug lets both requests reach the database and stop before writes.
            var before = probe.Count;
            await Assert.ThrowsAsync<DiscoveryException>(() => store.CreateAsync(owner,
                new() { Title = "Small batch", Items = [shopItem, roasterItems[0], missing] }, ct));
            var smallReads = probe.Count - before;
            before = probe.Count;
            await Assert.ThrowsAsync<DiscoveryException>(() => store.CreateAsync(owner,
                new() { Title = "Large batch", Items = [shopItem, ..roasterItems, missing] }, ct));
            Assert.Equal(smallReads, probe.Count - before);

            var created = await store.CreateAsync(owner, new() { Title = "Batch", Items = [shopItem, ..roasterItems] }, ct);
            shop.SetHidden(true);
            await db.SaveChangesAsync(ct);
            var updated = await store.ReplaceItemsAsync(owner, created.Id, new([roasterItems[0], shopItem], created.Revision), ct);

            Assert.NotNull(updated);
            Assert.Equal(2, updated.ItemCount);
            Assert.Equal(roasterItems[0].Slug, Assert.Single(updated.Items).Address!.Slug);
            await transaction.CommitAsync(ct);
        }
        finally { await LivePostgresServer.DropDatabaseAsync(connection); }
    }
}
