using CoffeePeek.Contract.Dtos.EditorialCollections;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.EditorialCollections;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.DiscoveryAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.EditorialCollections;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Moq;
using Npgsql;
using Wolverine;
namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class EditorialCollectionsLiveTests
{
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MigrationPreservesPersonalListsAndRollbacksCannotLoseEditorialContent()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        var connection = await LivePostgresServer.CreateDatabaseAsync("editorialtransactions", Ct);
        try
        {
            await using var db = Context(connection);
            const string migration = "20261130230131_AddEditorialCollections";
            var previous = db.Database.GetMigrations().TakeWhile(m => m != migration).Last();
            await db.GetService<IMigrator>().MigrateAsync(previous, Ct);
            var actor = Guid.NewGuid();
            var personal = SavedCollection.CreateList(actor, Guid.NewGuid(), "Personal", null, "private");
            db.SavedCollections.Add(personal);
            await db.SaveChangesAsync(Ct);
            await db.Database.MigrateAsync(Ct);
            Assert.False(db.Database.HasPendingModelChanges());
            Assert.Equal(personal.Id, (await db.SavedCollections.SingleAsync(Ct)).Id);
            var shop = await SeedAsync(db, actor, "transaction");
            var cover = Covers();
            var store = Store(db, cover.Object);
            await using (var transaction = await db.Database.BeginTransactionAsync(Ct))
            {
                await Assert.ThrowsAsync<DomainException>(() => store.CreateAsync(actor,
                    new() { RequestId = Guid.NewGuid(), Draft = new() { TitleRu = "" } }, Ct));
                await transaction.RollbackAsync(Ct);
            }
            db.ChangeTracker.Clear();
            Assert.Equal(0, await db.EditorialCollections.CountAsync(Ct));
            Assert.Equal(0, await db.EditorialCollectionRevisions.CountAsync(Ct));
            Assert.Equal(0, await db.EditorialCollectionAudits.CountAsync(Ct));
            Assert.Equal(0, await db.EditorialCollectionOperations.CountAsync(Ct));
            EditorialCollectionAdminDto created;
            await using var observer = Context(connection);
            await using (var transaction = await db.Database.BeginTransactionAsync(Ct))
            {
                created = await store.CreateAsync(actor, CreateRequest(shop.Id), Ct);
                Assert.Equal(0, await observer.EditorialCollections.CountAsync(Ct));
                await transaction.CommitAsync(Ct);
            }
            Assert.Equal(1, await observer.EditorialCollections.CountAsync(Ct));
            Assert.Equal(1, await observer.EditorialCollectionRevisions.CountAsync(Ct));
            Assert.Equal(1, await observer.EditorialCollectionAudits.CountAsync(Ct));
            Assert.Equal(1, await observer.EditorialCollectionOperations.CountAsync(Ct));
            await using (var transaction = await db.Database.BeginTransactionAsync(Ct))
            {
                await store.SaveAsync(actor, created.Id, new() { RequestId = Guid.NewGuid(), ExpectedRevision = created.Revision,
                    Draft = new() { TitleRu = "Rolled back", Items = [new() { ShopId = shop.Id }] } }, Ct);
                await transaction.RollbackAsync(Ct);
            }
            db.ChangeTracker.Clear();
            Assert.Equal("Editorial", (await store.GetAdminAsync(created.Id, Ct))!.Draft.TitleRu);
            Assert.Equal(1, await observer.EditorialCollectionRevisions.CountAsync(Ct));
            Assert.Equal(1, await observer.EditorialCollectionAudits.CountAsync(Ct));
            Assert.Equal(1, await observer.EditorialCollectionOperations.CountAsync(Ct));
            var rollback = db.GetService<IMigrator>().GenerateScript(migration, previous, MigrationsSqlGenerationOptions.NoTransactions);
            var rejected = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(rollback, Ct));
            Assert.Contains("Editorial collections exist", rejected.MessageText);
            Assert.Equal(1, await observer.EditorialCollections.CountAsync(Ct));
            Assert.Equal(personal.Id, (await observer.SavedCollections.SingleAsync(Ct)).Id);
        }
        finally { await LivePostgresServer.DropDatabaseAsync(connection); }
    }

    [Fact]
    public async Task ConcurrentDuplicateRequestsReplayAndStaleWritersCannotOverwrite()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        var connection = await LivePostgresServer.CreateDatabaseAsync("editoriallocks", Ct);
        try
        {
            var actor = Guid.NewGuid();
            Guid shopId;
            await using (var seed = Context(connection))
            {
                await seed.Database.MigrateAsync(Ct);
                shopId = (await SeedAsync(seed, actor, "lock")).Id;
            }
            var cover = Covers();
            await using var first = Context(connection); await using var second = Context(connection);
            var request = CreateRequest(shopId);
            EditorialCollectionAdminDto created;
            await using (var firstTx = await first.Database.BeginTransactionAsync(Ct))
            await using (var secondTx = await second.Database.BeginTransactionAsync(Ct))
            {
                created = await Store(first, cover.Object).CreateAsync(actor, request, Ct);
                var waiting = Store(second, cover.Object).CreateAsync(actor, request, Ct);
                await LivePostgresServer.WaitForLockWaitsAsync(connection, "advisory", 1, Ct);
                await firstTx.CommitAsync(Ct);
                var replay = await waiting;
                Assert.Equal(created.Id, replay.Id);
                Assert.Equal(created.DraftRevisionId, replay.DraftRevisionId);
                await secondTx.CommitAsync(Ct);
            }
            cover.Verify(c => c.ClaimAsync(actor, created.Id, "editorial-upload", Ct), Times.Once);
            first.ChangeTracker.Clear(); second.ChangeTracker.Clear();
            await using (var firstTx = await first.Database.BeginTransactionAsync(Ct))
            await using (var secondTx = await second.Database.BeginTransactionAsync(Ct))
            {
                await Store(first, cover.Object).SaveAsync(actor, created.Id, new() { RequestId = Guid.NewGuid(),
                    ExpectedRevision = created.Revision, Draft = new() { TitleRu = "Committed", Items = [new() { ShopId = shopId }] } }, Ct);
                var waiting = Store(second, cover.Object).SaveAsync(Guid.NewGuid(), created.Id, new() { RequestId = Guid.NewGuid(),
                    ExpectedRevision = created.Revision, Draft = new() { TitleRu = "Stale", Items = [new() { ShopId = shopId }] } }, Ct);
                await LivePostgresServer.WaitForLockWaitsAsync(connection, "advisory", 1, Ct);
                await firstTx.CommitAsync(Ct);
                var conflict = await Assert.ThrowsAsync<EditorialCollectionException>(() => waiting);
                Assert.Equal("REVISION_CONFLICT", conflict.ErrorCode);
                Assert.Equal(created.Revision + 1, conflict.CurrentRevision);
                await secondTx.RollbackAsync(Ct);
            }
            await using var reader = Context(connection);
            Assert.Equal("Committed", (await Store(reader, cover.Object).GetAdminAsync(created.Id, Ct))!.Draft.TitleRu);
            Assert.Equal(1, await reader.EditorialCollections.CountAsync(Ct));
            Assert.Equal(2, await reader.EditorialCollectionRevisions.CountAsync(Ct));
            Assert.Equal(2, await reader.EditorialCollectionOperations.CountAsync(Ct));
            Assert.Equal(2, await reader.EditorialCollectionAudits.CountAsync(Ct));
        }
        finally { await LivePostgresServer.DropDatabaseAsync(connection); }
    }

    [Fact]
    public async Task PublishedProjectionUsesTheSameEligibilityForFeedCountAndItemsAfterCityDrift()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        var connection = await LivePostgresServer.CreateDatabaseAsync("editorialprojection", Ct);
        try
        {
            await using var db = Context(connection);
            await db.Database.MigrateAsync(Ct);
            var actor = Guid.NewGuid();
            var shop = await SeedAsync(db, actor, "projection");
            var city = await db.Cities.SingleAsync(c => c.Id == shop.Location.CityId, Ct);
            var second = new CoffeeShop(null, "Second", null, PriceRange.Moderate, Guid.NewGuid());
            second.SetPublicSlug("projection-second"); second.SetLocation(city.Id, "Second address", 53.91m, 27.51m);
            db.Shops.Add(second); await db.SaveChangesAsync(Ct);
            var store = Store(db, Covers().Object);
            EditorialCollectionAdminDto created;
            await using (var tx = await db.Database.BeginTransactionAsync(Ct))
            {
                created = await store.CreateAsync(actor, new() { RequestId = Guid.NewGuid(), Draft = new() {
                    TitleRu = "Город", TitleBe = "Горад", Scope = "City", CityId = city.Id,
                    CoverUpload = new("editorial-upload"), Items = [new() { ShopId = second.Id }, new() { ShopId = shop.Id }] } }, Ct);
                created = await store.PublishAsync(actor, created.Id, new() { RequestId = Guid.NewGuid(),
                    ExpectedRevision = created.Revision, RevisionId = created.DraftRevisionId }, Ct);
                await tx.CommitAsync(Ct);
            }
            var first = (await store.GetPublicAsync(created.Slug, 1, "be", Ct))!;
            Assert.Equal("Горад", first.Title);
            Assert.Equal(2, first.VisibleShopCount);
            Assert.Equal(second.Id, Assert.Single(first.Items).ShopId);
            Assert.Equal(shop.Id, Assert.Single((await store.PublicItemsAsync(created.Slug, first.NextCursor, 1, "be", Ct))!.Items).ShopId);
            Assert.Empty((await store.ListPublicAsync(null, true, null, 20, "ru", Ct)).Items);
            Assert.Single((await store.ListPublicAsync(city.PublicSlug, true, null, 20, "ru", Ct)).Items);
            var options = await store.ShopOptionsAsync("Second", city.Id, null, 20, Ct);
            Assert.Equal(second.Id, Assert.Single(options.Items).ShopId);
            var other = new City("Other city"); db.Cities.Add(other);
            second.SetLocation(other.Id, "Moved address", 53.92m, 27.52m);
            shop.SetHidden(true); await db.SaveChangesAsync(Ct);
            Assert.Empty((await store.ListPublicAsync(city.PublicSlug, true, null, 20, "ru", Ct)).Items);
            var detail = (await store.GetPublicAsync(created.Slug, 20, "ru", Ct))!;
            Assert.Equal(0, detail.VisibleShopCount); Assert.Empty(detail.Items);
            var editor = (await store.GetAdminAsync(created.Id, Ct))!;
            Assert.Equal(2, editor.Draft.TotalShopCount);
            Assert.Equal("CityChanged", editor.Draft.Items.Single(i => i.ShopId == second.Id).UnavailableReason);
            Assert.Equal("Hidden", editor.Draft.Items.Single(i => i.ShopId == shop.Id).UnavailableReason);
        }
        finally { await LivePostgresServer.DropDatabaseAsync(connection); }
    }

    private static CreateEditorialCollectionRequest CreateRequest(Guid shopId) => new() { RequestId = Guid.NewGuid(),
        Draft = new() { TitleRu = "Editorial", CoverUpload = new("editorial-upload"), Items = [new() { ShopId = shopId }] } };

    private static Mock<IEditorialCollectionCoverStore> Covers()
    {
        var covers = new Mock<IEditorialCollectionCoverStore>(MockBehavior.Strict);
        var photo = Guid.NewGuid();
        covers.Setup(c => c.ClaimAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), "editorial-upload", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EditorialCollectionCover(photo, $"editorial-covers/sealed/{photo:N}/card.jpg", "image/jpeg", 100));
        return covers;
    }

    private async Task<CoffeeShop> SeedAsync(ShopsDbContext db, Guid actor, string slug)
    {
        var city = new City(slug + " city"); city.SetPublicSlug(slug + "-city");
        var shop = new CoffeeShop(null, slug, null, PriceRange.Moderate, Guid.NewGuid());
        shop.SetPublicSlug(slug); shop.SetLocation(city.Id, "Street 1", 53.9m, 27.5m);
        db.Cities.Add(city); db.Shops.Add(shop); await db.SaveChangesAsync(Ct);
        return shop;
    }

    private static EditorialCollectionsStore Store(ShopsDbContext db, IEditorialCollectionCoverStore cover) =>
        new(db, cover, Mock.Of<IMessageBus>());

    private static ShopsDbContext Context(string connection) => new(new DbContextOptionsBuilder<ShopsDbContext>().UseNpgsql(connection).Options);
}
