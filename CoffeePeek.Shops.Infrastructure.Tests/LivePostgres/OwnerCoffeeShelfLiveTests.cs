using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Events.Moderation;
using CoffeePeek.Contract.Events.Shops;
using CoffeePeek.Shops.Infrastructure.Consumers;
using CoffeePeek.Contract.Dtos.Discovery;
using CoffeePeek.Shops.Persistance.Discovery;
using CoffeePeek.Shops.Persistance.PublicAddresses;
using CoffeePeek.Shared.Kernel.Options;
using Microsoft.Extensions.Options;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Owner.CoffeeShelf;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeProductAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Repositories;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;
using Moq;
using Wolverine;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class OwnerCoffeeShelfLiveTests : IClassFixture<ShopsLiveDatabase>
{
    private readonly ShopsLiveDatabase fixture;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly Guid owner = Guid.NewGuid();
    private readonly string slug = "pack-" + Guid.NewGuid().ToString("N");

    public OwnerCoffeeShelfLiveTests(ShopsLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }

    private async Task<(Guid Shop, Guid Branch, Guid Product)> SeedAsync()
    {
        await using var db = fixture.Context(false);
        var city = new City(slug);
        var shop = ShopsLiveDatabase.NewShop("First", city.Id);
        var branch = ShopsLiveDatabase.NewShop("Second", city.Id);
        shop.SetPublicSlug(slug);
        branch.SetPublicSlug(slug + "-second");
        shop.AssignOwner(owner);
        branch.AssignOwner(owner);
        var roaster = new Roaster(slug);
        roaster.SetPublicSlug(slug);
        var product = new CoffeeProduct(roaster.Id, new("Test coffee", null, "roasted_beans", "whole_beans",
            "unknown", null, null, null, null, null, [], [], [], []));
        product.SetPublicSlug(slug);
        product.SetStatus(CoffeePublicationStatus.Published);
        var source = new CoffeeProductSource(product, "live.example", slug, "https://live.example/coffee");
        source.UpdateMetadata(slug, source.SourceUrl, null, null, "{}", DateTime.UtcNow);
        product.AttachSource(source);
        foreach (var grams in new[] { 250, 250, 500 })
            source.AttachVariant(new CoffeeVariant(source, Guid.NewGuid().ToString(), grams, 20, "BYN", CoffeeAvailability.OutOfStock));
        db.AddRange(city, shop, branch, roaster, product);
        await db.SaveChangesAsync(Ct);
        return (shop.Id, branch.Id, product.Id);
    }

    private async Task<OwnerCoffeeShelfDto?> ReadAsync(Guid id, Guid? actor = null)
    {
        await using var db = fixture.Context(false);
        return await new OwnerCoffeeShelfStore(db).ReadAsync(id, actor ?? owner, Ct);
    }

    private static Task<Response<OwnerCoffeeShelfDto>> PutAsync(ShopsDbContext db, ReplaceOwnerCoffeeShelfCommand command) =>
        OwnerCoffeeShelfHandler.Handle(command, new OwnerCoffeeShelfStore(db), Mock.Of<IMessageBus>(), Ct);

    private async Task<Response<OwnerCoffeeShelfDto>> WriteAsync(ReplaceOwnerCoffeeShelfCommand command)
    {
        await using var db = fixture.Context(false);
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var result = await PutAsync(db, command);
        await db.SaveChangesAsync(Ct);
        await tx.CommitAsync(Ct);
        return result;
    }

    private async Task<PublicShopCoffeeShelf?> PublicAsync(string address)
    {
        await using var db = fixture.Context(true);
        var store = new DiscoveryQueryStore(db, new PublicAddressService(db), Options.Create(new MediaPublicUrlOptions()));
        return await store.ShopCoffeeShelfAsync(address, Ct);
    }

    [Fact]
    public async Task PublicShelfIsBranchScopedAndExcludesHiddenClosedOrUnpublishedStock()
    {
        var (shop, _, product) = await SeedAsync();
        var empty = (await PublicAsync(slug))!;
        Assert.Empty(empty.Items);
        Assert.Matches("^[a-f0-9]{64}$", empty.ShelfVersion);
        Assert.NotEqual(empty.ShelfVersion, (await PublicAsync(slug + "-second"))!.ShelfVersion);
        Assert.Null(await PublicAsync(slug.ToUpperInvariant()));
        Assert.Null(await PublicAsync("missing-" + slug));
        Assert.True((await WriteAsync(new(shop, owner, 0, [new(slug, 250, true), new(slug, 500, false)]))).IsSuccess);
        var current = (await PublicAsync(slug))!;
        Assert.NotEqual(empty.ShelfVersion, current.ShelfVersion);
        Assert.Equal(current.ShelfVersion, (await PublicAsync(slug))!.ShelfVersion);
        Assert.Equal(new PublicShopCoffeePack(slug, "Test coffee", slug, 250), Assert.Single(current.Items));
        Assert.Empty((await PublicAsync(slug + "-second"))!.Items);
        await using var db = fixture.Context(false);
        var entity = await db.Shops.SingleAsync(x => x.Id == shop, Ct);
        entity.SetHidden(true);
        await db.SaveChangesAsync(Ct);
        Assert.Null(await PublicAsync(slug));
        entity.SetHidden(false);
        entity.SetStatus(CoffeeShopStatus.TemporarilyClosed);
        await db.SaveChangesAsync(Ct);
        Assert.Null(await PublicAsync(slug));
        entity.SetStatus(CoffeeShopStatus.Active);
        (await db.CoffeeProducts.SingleAsync(x => x.Id == product, Ct)).SetStatus(CoffeePublicationStatus.Archived);
        await db.SaveChangesAsync(Ct);
        var withdrawn = (await PublicAsync(slug))!;
        Assert.Empty(withdrawn.Items);
        Assert.NotEqual(current.ShelfVersion, withdrawn.ShelfVersion);
    }

    private static ShopCoffeeShelfChangeProcessor ChangeProcessor(ShopsDbContext db) =>
        new(db, new DiscoveryQueryStore(db, new PublicAddressService(db), Options.Create(new MediaPublicUrlOptions())),
            new OwnerCoffeeShelfStore(db));

    private async Task<ShopCoffeeShelfChangeResultV1> ApplyAsync(ApplyShopCoffeeShelfChangeV1 command, bool rollback = false)
    {
        await using var db = fixture.Context(true);
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var result = await ApplyShopCoffeeShelfChangeHandler.Handle(command, ChangeProcessor(db), db, Mock.Of<IMessageBus>(), Ct);
        if (rollback) await tx.RollbackAsync(Ct);
        else await tx.CommitAsync(Ct);
        return result;
    }

    [Fact]
    public async Task ShelfSuggestion_OnlyChangesProposedPacks_OneReceiptDespiteConcurrentReplayAndRollback()
    {
        var (shop, branch, _) = await SeedAsync();
        Assert.True((await WriteAsync(new(shop, owner, 0, [new(slug, 250, true)]))).IsSuccess);
        var version = (await PublicAsync(slug))!.ShelfVersion;
        var patch = new ShopCoffeeShelfChange(version, [new(slug, 500, true)]);
        var command = new ApplyShopCoffeeShelfChangeV1(Guid.NewGuid(), shop, Guid.NewGuid(), patch);
        await using var db = fixture.Context(true);
        var validation = ChangeProcessor(db);
        Assert.Equal(204, await validation.ValidateAsync(shop, slug, patch, Ct));
        Assert.Equal(404, await validation.ValidateAsync(branch, slug, patch, Ct));
        Assert.Equal(409, await validation.ValidateAsync(branch, slug + "-second", patch, Ct));
        Assert.Equal(400, await validation.ValidateAsync(shop, slug, new(version, [new(slug, 123, true)]), Ct));
        Assert.Equal(400, await validation.ValidateAsync(shop, slug, new(version, [new(slug, 250, true)]), Ct));
        Assert.Equal(400, await validation.ValidateAsync(shop, slug, new(version, [new(slug, 500, false)]), Ct));
        Assert.Null((await ApplyAsync(command, rollback: true)).RejectionReason);
        Assert.False(await db.ShopCoffeeShelfChangeReceipts.AnyAsync(x => x.RequestId == command.RequestId, Ct));
        Assert.False(await db.AppliedShopChangeRequests.AnyAsync(x => x.Id == command.RequestId, Ct));
        Assert.Single((await PublicAsync(slug))!.Items);
        var applied = await Task.WhenAll(ApplyAsync(command), ApplyAsync(command));
        Assert.All(applied, result => Assert.Null(result.RejectionReason));
        Assert.Equal(applied[0], applied[1]);
        Assert.Equal(1, await db.ShopCoffeeShelfChangeReceipts.CountAsync(x => x.RequestId == command.RequestId, Ct));
        var edit = await db.AppliedShopChangeRequests.SingleAsync(x => x.Id == command.RequestId, Ct);
        Assert.Equal(shop, edit.ShopId);
        Assert.Equal(command.ReviewerId, edit.ApprovedByUserId);
        Assert.Equal(applied[0].CompletedAtUtc, edit.AppliedAtUtc);
        Assert.Equal(2, (await ReadAsync(shop))!.Revision);
        var updated = (await PublicAsync(slug))!;
        Assert.Equal([250, 500], updated.Items.Select(x => x.WeightGrams).ToArray());
        var remove = new ShopCoffeeShelfChange((await PublicAsync(slug))!.ShelfVersion, [new(slug, 250, false)]);
        Assert.Null((await ApplyAsync(command with { RequestId = Guid.NewGuid(), Change = remove })).RejectionReason);
        Assert.Equal(500, Assert.Single((await PublicAsync(slug))!.Items).WeightGrams);
        Assert.False((await ReadAsync(shop))!.Items.Single(x => x.WeightGrams == 250).IsAvailable);
        Assert.Empty((await PublicAsync(slug + "-second"))!.Items);
    }

    [Fact]
    public async Task ShelfSuggestion_DriftAndWithdrawalBecomeDurableRejections()
    {
        var (shop, _, product) = await SeedAsync();
        var version = (await PublicAsync(slug))!.ShelfVersion;
        var command = new ApplyShopCoffeeShelfChangeV1(Guid.NewGuid(), shop, Guid.NewGuid(), new(version, [new(slug, 500, true)]));
        Assert.True((await WriteAsync(new(shop, owner, 0, [new(slug, 250, true)]))).IsSuccess);
        var stale = await ApplyAsync(command);
        Assert.Contains("changed", stale.RejectionReason);
        Assert.Equal(250, Assert.Single((await PublicAsync(slug))!.Items).WeightGrams);
        await using var db = fixture.Context(false);
        var entity = await db.Shops.SingleAsync(x => x.Id == shop, Ct);
        var current = command with { RequestId = Guid.NewGuid(), Change = command.Change with { ShelfVersion = (await PublicAsync(slug))!.ShelfVersion } };
        entity.SetHidden(true);
        await db.SaveChangesAsync(Ct);
        var denied = await ApplyAsync(current);
        Assert.NotNull(denied.RejectionReason);
        entity.SetHidden(false);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(denied, await ApplyAsync(current));
        Assert.False(await db.AppliedShopChangeRequests.AnyAsync(x => x.ShopId == shop, Ct));
        (await db.CoffeeProducts.SingleAsync(x => x.Id == product, Ct)).SetStatus(CoffeePublicationStatus.Archived);
        await db.SaveChangesAsync(Ct);
        Assert.NotNull((await ApplyAsync(current with { RequestId = Guid.NewGuid() })).RejectionReason);
        Assert.Equal(1, (await ReadAsync(shop))!.Revision);
    }

    [Fact]
    public async Task ReplacesOneBranchOnly_AndDoesNotMutateOffers()
    {
        var (shop, branch, product) = await SeedAsync();
        Assert.Empty((await ReadAsync(shop))!.Items);
        var first = new ShopCoffeeShelfSelection(slug, 250, true);
        var second = new ShopCoffeeShelfSelection(slug, 500, true);
        Assert.True((await WriteAsync(new(shop, owner, 0, [second, first]))).IsSuccess);
        Assert.True((await WriteAsync(new(branch, owner, 0, [first]))).IsSuccess);
        var shelf = (await ReadAsync(shop))!;
        Assert.Equal(1, shelf.Revision);
        Assert.Equal([250, 500], shelf.Items.Select(x => x.WeightGrams).ToArray());
        var same = await WriteAsync(new(shop, owner, 1, [first, second]));
        Assert.Equal(1, same.Data!.Revision);
        Assert.True((await WriteAsync(new(shop, owner, 1, [first with { IsAvailable = false }, second]))).IsSuccess);
        var update = (await ReadAsync(shop))!;
        Assert.False(update.Items[0].IsAvailable);
        Assert.True(update.Items[1].IsAvailable);
        Assert.True(Assert.Single((await ReadAsync(branch))!.Items).IsAvailable);
        Assert.True((await WriteAsync(new(shop, owner, 2, []))).IsSuccess);
        Assert.Empty((await ReadAsync(shop))!.Items);
        Assert.Single((await ReadAsync(branch))!.Items);
        await using var db = fixture.Context(false);
        var offers = await db.Set<CoffeeVariant>().Where(x => x.Source.CoffeeProductId == product).ToArrayAsync(Ct);
        Assert.Equal(3, offers.Length);
        Assert.All(offers, x =>
        {
            Assert.Equal(20m, x.Price);
            Assert.Equal("online", x.AvailabilityScope);
            Assert.Equal(CoffeeAvailability.OutOfStock, x.Availability);
        });
    }

    [Theory]
    [InlineData(CoffeePublicationStatus.Draft)]
    [InlineData(CoffeePublicationStatus.Archived)]
    public async Task InvalidOrUnpublishedPacksNeverReplaceCurrentItems(CoffeePublicationStatus status)
    {
        var (shop, _, product) = await SeedAsync();
        var original = new ShopCoffeeShelfSelection(slug, 250, true);
        Assert.True((await WriteAsync(new(shop, owner, 0, [original]))).IsSuccess);
        ShopCoffeeShelfSelection[][] invalid =
        [
            [original, original], [original with { WeightGrams = 400 }], [original with { CoffeeSlug = "missing" }],
            [original with { CoffeeSlug = "NOT CANONICAL" }], [null!], Enumerable.Range(1, 101).Select(i => original with { WeightGrams = i }).ToArray()
        ];
        foreach (var items in invalid)
            Assert.Equal(400, (await WriteAsync(new(shop, owner, 1, items))).StatusCode);
        Assert.True(Assert.Single((await ReadAsync(shop))!.Items).IsAvailable);
        await using var db = fixture.Context(false);
        (await db.CoffeeProducts.SingleAsync(x => x.Id == product, Ct)).SetStatus(status);
        await db.SaveChangesAsync(Ct);
        Assert.Empty((await ReadAsync(shop))!.Items);
        Assert.Equal(400, (await WriteAsync(new(shop, owner, 1, [original]))).StatusCode);
    }

    [Fact]
    public async Task AdminAndOwnerShareRevisionAndOnlyOneConcurrentWriteWins()
    {
        var (shop, branch, _) = await SeedAsync();
        var admin = Guid.NewGuid();
        var pack = new ShopCoffeeShelfSelection(slug, 250, true);
        async Task<Response<OwnerCoffeeShelfDto>> AdminWriteAsync(Guid id, long revision, ShopCoffeeShelfSelection[] items)
        {
            await using var db = fixture.Context(false);
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            var result = await AdminCoffeeShelfHandler.Handle(new ReplaceAdminCoffeeShelfCommand(id, admin, revision, items),
                new OwnerCoffeeShelfStore(db), Mock.Of<IMessageBus>(), Ct);
            await db.SaveChangesAsync(Ct);
            await tx.CommitAsync(Ct);
            return result;
        }

        Assert.Equal(404, (await AdminWriteAsync(Guid.NewGuid(), 0, [pack])).StatusCode);
        Assert.Equal(400, (await AdminWriteAsync(shop, 0, [pack with { WeightGrams = 42 }])).StatusCode);
        var results = await Task.WhenAll(AdminWriteAsync(shop, 0, [pack]),
            WriteAsync(new(shop, owner, 0, [pack with { WeightGrams = 500 }])));
        var success = Assert.Single(results, x => x.IsSuccess);
        Assert.Equal(409, Assert.Single(results, x => !x.IsSuccess).StatusCode);
        await using var reader = fixture.Context(false);
        var adminView = await new OwnerCoffeeShelfStore(reader).ReadForAdminAsync(shop, Ct);
        Assert.Equal(1, adminView!.Revision);
        Assert.Equal(success.Data!.Items, adminView.Items);
        Assert.Equal(adminView.Items, (await ReadAsync(shop))!.Items);
        Assert.True((await AdminWriteAsync(shop, 1, [])).IsSuccess);
        Assert.Equal(409, (await WriteAsync(new(shop, owner, 1, [pack]))).StatusCode);
        Assert.Empty((await ReadAsync(shop))!.Items);
        Assert.Empty((await ReadAsync(branch))!.Items);
    }

    [Fact]
    public async Task OnlyCurrentOwnerMayReadOrReplace()
    {
        var (shop, _, _) = await SeedAsync();
        var next = Guid.NewGuid();
        Assert.Null(await ReadAsync(shop, next));
        Assert.Equal(404, (await WriteAsync(new(shop, next, 0, []))).StatusCode);
        await using var db = fixture.Context(false);
        var entity = await db.Shops.SingleAsync(x => x.Id == shop, Ct);
        entity.AssignOwner(next);
        entity.AdvanceProfileRevision();
        await db.SaveChangesAsync(Ct);
        Assert.Null(await ReadAsync(shop));
        Assert.Equal(404, (await WriteAsync(new(shop, owner, 0, []))).StatusCode);
        Assert.Equal(409, (await WriteAsync(new(shop, next, 0, []))).StatusCode);
        Assert.Equal(1, (await ReadAsync(shop, next))!.Revision);
    }

    [Fact]
    public async Task ConcurrentFirstInsertIsSerialized_AndLateRollbackLeavesNoPartialChanges()
    {
        var (shop, _, _) = await SeedAsync();
        var command = new ReplaceOwnerCoffeeShelfCommand(shop, owner, 0, [new(slug, 250, true)]);
        await using (var db = fixture.Context(false))
        await using (var tx = await db.Database.BeginTransactionAsync(Ct))
        {
            Assert.True((await PutAsync(db, command)).IsSuccess);
            await db.SaveChangesAsync(Ct);
            Assert.Empty((await ReadAsync(shop))!.Items);
            await tx.RollbackAsync(Ct);
        }
        var results = await Task.WhenAll(WriteAsync(command), WriteAsync(command with
        {
            Items = [new(slug, 250, false), new(slug, 500, true)]
        }));
        var success = Assert.Single(results, x => x.IsSuccess);
        Assert.Equal(409, Assert.Single(results, x => !x.IsSuccess).StatusCode);
        var shelf = (await ReadAsync(shop))!;
        Assert.Equal(1, shelf.Revision);
        Assert.Equal(success.Data!.Items, shelf.Items);
    }
}
