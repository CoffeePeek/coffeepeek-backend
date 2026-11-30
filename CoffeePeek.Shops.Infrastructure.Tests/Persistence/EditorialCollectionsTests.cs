using System.Text.Json;
using CoffeePeek.Contract.Dtos.EditorialCollections;
using CoffeePeek.Contract.Events;
using CoffeePeek.Shops.Application.Features.EditorialCollections;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Entities;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.EditorialCollections;
using Microsoft.EntityFrameworkCore;
using Moq;
using Wolverine;
namespace CoffeePeek.Shops.Infrastructure.Tests.Persistence;

public sealed class EditorialCollectionsTests
{
    private readonly Guid actor = Guid.NewGuid();
    private readonly Mock<IEditorialCollectionCoverStore> covers = new(MockBehavior.Strict);
    private readonly Mock<IMessageBus> bus = new();
    private CancellationToken Ct => TestContext.Current.CancellationToken;
    private static ShopsDbContext Database() => new(new DbContextOptionsBuilder<ShopsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private EditorialCollectionsStore Store(ShopsDbContext db) => new(db, covers.Object, bus.Object);

    [Fact]
    public async Task DraftEditsAndShowRestoreOnlyTheLastPublishedRevision()
    {
        await using var db = Database(); var store = Store(db);
        var shop = await SeedAsync(db, "first");
        var created = await CreateAsync(store, "Published", shop.Id);
        Assert.Null(await store.GetPublicAsync(created.Slug, 20, "ru", Ct));
        var published = await PublishAsync(store, created);
        var edited = await store.SaveAsync(actor, created.Id, new() { RequestId = Guid.NewGuid(), ExpectedRevision = published.Revision,
            Draft = Draft("Unpublished edit", shop.Id) }, Ct);
        Assert.True(edited.HasUnpublishedChanges);
        Assert.Equal("Published", (await store.GetPublicAsync(created.Slug, 20, "ru", Ct))!.Title);
        var hidden = await store.HideAsync(actor, created.Id, Transition(edited.Revision), Ct);
        Assert.Null(await store.GetPublicAsync(created.Slug, 20, "ru", Ct));
        var shown = await store.ShowAsync(Guid.NewGuid(), created.Id, Transition(hidden.Revision), Ct);
        Assert.Equal(published.PublishedRevisionId, shown.PublishedRevisionId);
        Assert.Equal("Published", (await store.GetPublicAsync(created.Slug, 20, "ru", Ct))!.Title);
        Assert.Equal("Unpublished edit", shown.Draft.TitleRu);
        Assert.Equal(2, await db.EditorialCollectionRevisions.CountAsync(Ct));
        Assert.Equal(5, (await store.HistoryAsync(created.Id, Ct)).Length);
    }

    [Fact]
    public async Task CreateReplayDoesNotDuplicateCoverClaimsDocumentsOrAudit()
    {
        await using var db = Database(); var store = Store(db);
        var shop = await SeedAsync(db, "retry");
        var upload = Cover("retry");
        var request = new CreateEditorialCollectionRequest { RequestId = Guid.NewGuid(), Draft = Draft("Retry", shop.Id, upload) };
        var first = await store.CreateAsync(actor, request, Ct);
        var repeated = await store.CreateAsync(actor, request, Ct);
        Assert.Equal(JsonSerializer.Serialize(first), JsonSerializer.Serialize(repeated));
        Assert.Single(await db.EditorialCollections.ToArrayAsync(Ct));
        Assert.Single(await db.EditorialCollectionOperations.ToArrayAsync(Ct));
        Assert.Single(await db.EditorialCollectionAudits.ToArrayAsync(Ct));
        covers.Verify(c => c.ClaimAsync(actor, first.Id, upload.StorageKey, Ct), Times.Once);
        bus.Verify(b => b.PublishAsync(It.Is<EditorialCollectionCoverAttachedEvent>(e => e.CollectionId == first.Id), It.IsAny<DeliveryOptions>()), Times.Once);
        var error = await Assert.ThrowsAsync<EditorialCollectionException>(() => store.CreateAsync(actor,
            new() { RequestId = request.RequestId, Draft = Draft("Different", shop.Id) }, Ct));
        Assert.Equal("IDEMPOTENCY_CONFLICT", error.ErrorCode);
    }

    [Fact]
    public async Task SaveReplayReturnsTheOriginalReceiptAfterLaterEdits()
    {
        await using var db = Database(); var store = Store(db);
        var shop = await SeedAsync(db, "save-retry");
        var initial = await CreateAsync(store, "Initial", shop.Id);
        var request = new SaveEditorialCollectionRequest { RequestId = Guid.NewGuid(), ExpectedRevision = initial.Revision, Draft = Draft("Second", shop.Id) };
        var second = await store.SaveAsync(actor, initial.Id, request, Ct);
        var third = await store.SaveAsync(actor, initial.Id, new() { RequestId = Guid.NewGuid(), ExpectedRevision = second.Revision, Draft = Draft("Third", shop.Id) }, Ct);
        var replay = await store.SaveAsync(actor, initial.Id, request, Ct);
        Assert.Equal(second.Revision, replay.Revision);
        Assert.Equal(second.DraftRevisionId, replay.DraftRevisionId);
        Assert.Equal(third.Revision, (await store.GetAdminAsync(initial.Id, Ct))!.Revision);
        Assert.Equal(3, await db.EditorialCollectionRevisions.CountAsync(Ct));
    }

    [Fact]
    public async Task StaleSaveCannotClaimMediaOrOverwriteTheDraft()
    {
        await using var db = Database(); var store = Store(db);
        var shop = await SeedAsync(db, "stale");
        var initial = await CreateAsync(store, "Current", shop.Id);
        var error = await Assert.ThrowsAsync<EditorialCollectionException>(() => store.SaveAsync(actor, initial.Id,
            new() { RequestId = Guid.NewGuid(), ExpectedRevision = initial.Revision - 1,
                Draft = Draft("Stale", shop.Id, new("never-claimed")) }, Ct));
        Assert.Equal("REVISION_CONFLICT", error.ErrorCode);
        Assert.Equal(initial.Revision, error.CurrentRevision);
        Assert.Equal("Current", (await store.GetAdminAsync(initial.Id, Ct))!.Draft.TitleRu);
        covers.Verify(c => c.ClaimAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), "never-claimed", Ct), Times.Never);
    }

    [Fact]
    public async Task PublicCountAndOrderFollowAvailabilityWhileAdminRetainsPlaceholders()
    {
        await using var db = Database(); var store = Store(db);
        var first = await SeedAsync(db, "available");
        var hidden = await SeedAsync(db, "hidden");
        var deleted = await SeedAsync(db, "deleted");
        var temporary = await SeedAsync(db, "temporary");
        var created = await CreateAsync(store, "Places", temporary.Id, hidden.Id, deleted.Id, first.Id);
        await PublishAsync(store, created);
        hidden.SetHidden(true); temporary.AddSchedule(Enum.GetValues<DayOfWeek>().Select(day => ShopSchedule.Create(day, true, [])).ToList());
        db.Shops.Remove(deleted); await db.SaveChangesAsync(Ct);
        var detail = (await store.GetPublicAsync(created.Slug, 1, "ru", Ct))!;
        Assert.Equal(2, detail.VisibleShopCount);
        Assert.Equal(temporary.Id, Assert.Single(detail.Items).ShopId);
        Assert.False(detail.Items[0].IsOpen);
        var remaining = (await store.PublicItemsAsync(created.Slug, detail.NextCursor, 1, "ru", Ct))!;
        Assert.Equal(first.Id, Assert.Single(remaining.Items).ShopId);
        var editor = (await store.GetAdminAsync(created.Id, Ct))!;
        Assert.Equal(4, editor.Draft.TotalShopCount);
        Assert.Equal(2, editor.Draft.VisibleShopCount);
        Assert.Equal("Hidden", editor.Draft.Items.Single(i => i.ShopId == hidden.Id).UnavailableReason);
        Assert.Equal("Deleted", editor.Draft.Items.Single(i => i.ShopId == deleted.Id).UnavailableReason);
        Assert.Single((await store.ListPublicAsync(null, true, null, 20, "ru", Ct)).Items);
        first.SetHidden(true); temporary.SetStatus(CoffeeShopStatus.TemporarilyClosed); await db.SaveChangesAsync(Ct);
        Assert.Equal("TemporarilyClosed", (await store.GetAdminAsync(created.Id, Ct))!.Draft.Items.Single(i => i.ShopId == temporary.Id).UnavailableReason);
        Assert.Empty((await store.ListPublicAsync(null, true, null, 20, "ru", Ct)).Items);
        Assert.Empty((await store.GetPublicAsync(created.Slug, 20, "ru", Ct))!.Items);
    }

    [Fact]
    public async Task CoverExposureFollowsPublishedSnapshotButAllSavedCoversRemainReferenced()
    {
        await using var db = Database(); var store = Store(db);
        var shop = await SeedAsync(db, "cover");
        var first = await CreateAsync(store, "Photo", shop.Id);
        var published = await PublishAsync(store, first);
        var old = published.Published!.Cover!.PhotoId;
        var upload = Cover("replacement");
        var draft = await store.SaveAsync(actor, first.Id, new() { RequestId = Guid.NewGuid(), ExpectedRevision = published.Revision,
            Draft = Draft("Photo", shop.Id, upload) }, Ct);
        Assert.NotNull(await store.PublicCoverAsync(first.Slug, old, "card", Ct));
        Assert.Null(await store.PublicCoverAsync(first.Slug, draft.Draft.Cover!.PhotoId, "card", Ct));
        Assert.True(await store.IsCoverReferencedAsync(first.Id, old, Ct));
        Assert.NotNull(await store.AdminCoverAsync(first.Id, old, "source", Ct));
        await Assert.ThrowsAsync<EditorialCollectionException>(() => store.PublicCoverAsync(first.Slug, old, "source", Ct));
        await store.HideAsync(actor, first.Id, Transition(draft.Revision), Ct);
        Assert.Null(await store.PublicCoverAsync(first.Slug, old, "card", Ct));
        Assert.True(await store.IsCoverReferencedAsync(first.Id, old, Ct));
        Assert.DoesNotContain("storageKey", JsonSerializer.Serialize(await store.GetAdminAsync(first.Id, Ct)), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CitySelectionAndPublicationRecheckShopMoves()
    {
        await using var db = Database(); var store = Store(db);
        var shop = await SeedAsync(db, "moved");
        var city = await db.Cities.SingleAsync(c => c.Id == shop.Location.CityId, Ct);
        var request = new CreateEditorialCollectionRequest { RequestId = Guid.NewGuid(), Draft = new() { TitleRu = "City picks", Scope = "City",
            CityId = city.Id, CoverUpload = Cover("city"), Items = [new() { ShopId = shop.Id }] } };
        var created = await store.CreateAsync(actor, request, Ct);
        await PublishAsync(store, created);
        var other = new City("Other"); db.Cities.Add(other);
        shop.SetLocation(other.Id, "Moved", 53.9m, 27.5m); await db.SaveChangesAsync(Ct);
        Assert.Equal("CityChanged", (await store.GetAdminAsync(created.Id, Ct))!.Draft.Items[0].UnavailableReason);
        Assert.Empty((await store.GetPublicAsync(created.Slug, 20, "ru", Ct))!.Items);
        await Assert.ThrowsAsync<EditorialCollectionException>(() => store.PublishAsync(actor, created.Id,
            new() { RequestId = Guid.NewGuid(), ExpectedRevision = created.Revision + 1, RevisionId = created.DraftRevisionId }, Ct));
    }

    [Fact]
    public async Task MissingCoverOrUnavailableCompositionCannotBePublished()
    {
        await using var db = Database(); var store = Store(db);
        var shop = await SeedAsync(db, "unavailable");
        var noCover = await store.CreateAsync(actor, new() { RequestId = Guid.NewGuid(), Draft = Draft("Draft", shop.Id) }, Ct);
        await Assert.ThrowsAsync<EditorialCollectionException>(() => PublishAsync(store, noCover));
        var withCover = await CreateAsync(store, "Hidden", shop.Id);
        shop.SetHidden(true); await db.SaveChangesAsync(Ct);
        await Assert.ThrowsAsync<EditorialCollectionException>(() => PublishAsync(store, withCover));
        Assert.Null(await store.GetPublicAsync(withCover.Slug, 20, "ru", Ct));
    }

    private async Task<CoffeeShop> SeedAsync(ShopsDbContext db, string slug)
    {
        var city = new City(slug + " city"); city.SetPublicSlug(slug + "-city");
        var shop = new CoffeeShop(null, slug, null, PriceRange.Moderate, Guid.NewGuid());
        shop.SetPublicSlug(slug); shop.SetLocation(city.Id, "Street 1", 53.9m, 27.5m);
        db.Cities.Add(city); db.Shops.Add(shop); await db.SaveChangesAsync(Ct);
        return shop;
    }

    private Task<EditorialCollectionAdminDto> CreateAsync(EditorialCollectionsStore store, string title, params Guid[] ids) =>
        store.CreateAsync(actor, new() { RequestId = Guid.NewGuid(), Draft = new() { TitleRu = title, CoverUpload = Cover(Guid.NewGuid().ToString("N")),
            Items = ids.Select(id => new EditorialCollectionItemInput { ShopId = id }).ToArray() } }, Ct);

    private Task<EditorialCollectionAdminDto> PublishAsync(EditorialCollectionsStore store, EditorialCollectionAdminDto row) =>
        store.PublishAsync(actor, row.Id, new() { RequestId = Guid.NewGuid(), ExpectedRevision = row.Revision, RevisionId = row.DraftRevisionId }, Ct);

    private EditorialCoverUpload Cover(string key)
    {
        var photo = Guid.NewGuid();
        covers.Setup(c => c.ClaimAsync(actor, It.IsAny<Guid>(), key, Ct))
            .ReturnsAsync(new EditorialCollectionCover(photo, $"editorial-covers/sealed/{photo:N}/card.jpg", "image/jpeg", 100));
        return new(key, photo);
    }

    private static EditorialCollectionDraftInput Draft(string title, Guid shop, EditorialCoverUpload? upload = null) =>
        new() { TitleRu = title, CoverUpload = upload, Items = [new() { ShopId = shop }] };

    private static EditorialCollectionTransitionRequest Transition(long revision) => new() { RequestId = Guid.NewGuid(), ExpectedRevision = revision };
}
