using CoffeePeek.Contract.Events.Photo;
using CoffeePeek.Shared.Kernel.Media;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shops.Application.Features.CoffeeCatalog;
using CoffeePeek.Shops.Application.PublicAddresses;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeProductAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Persistance.CoffeeCatalog;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class CoffeeCutoutProjectionLiveTests(ShopsLiveDatabase fixture) : IClassFixture<ShopsLiveDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ResultBeforeBinding_AndDelayedFailure_KeepCutoutWithoutChangingShelfVersion()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        await using var db = fixture.Context(false);
        var photoId = Guid.NewGuid(); var hash = new string('a', 64); var key = $"coffees/{hash}.png";
        var ready = new CoffeeCutoutCompletedEvent(Guid.NewGuid(), photoId, key, CoffeeCutoutIdentity.RecipeVersion,
            "Ready", CoffeeCutoutIdentity.ObjectKey(hash, 1, new string('b', 64)), 300, 500, .99, null, DateTime.UtcNow);
        var projection = new CoffeeCutoutProjection(db);
        await projection.ApplyAsync(ready, Ct); // No product/source/photo row exists yet.
        await projection.ApplyAsync(ready, Ct); // Durable inbox redelivery is harmless too.
        await projection.ApplyAsync(ready with { Status = "Failed", StorageKey = null, Width = null, Height = null,
            UpdatedAtUtc = ready.UpdatedAtUtc.AddMinutes(-1), FailureCode = "old_attempt" }, Ct);
        var roaster = new Roaster("Roast"); roaster.SetPublicSlug($"roast-{roaster.Id:N}");
        var product = new CoffeeProduct(roaster.Id, new("Coffee", null, "roasted_beans", "whole_beans", "unknown",
            null, null, null, null, null, [], [], [], []));
        product.SetPublicSlug($"coffee-{product.Id:N}"); product.SetStatus(CoffeePublicationStatus.Published);
        var source = new CoffeeProductSource(product, "example.com", "p", "https://example.com/coffee");
        product.AttachSource(source);
        source.AttachPhoto(new(key, "https://example.com/photo.png", "pack.png", "image/png", 100, photoId));
        source.AttachVariant(new(source, "v", 250, 30, "BYN", CoffeeAvailability.InStock));
        db.Roasters.Add(roaster); db.CoffeeProducts.Add(product); await db.SaveChangesAsync(Ct);
        var store = new CoffeeCatalogStore(db, Options.Create(new MediaPublicUrlOptions { PublicEndpoint = "https://media.example", ShopBucketName = "shops" }),
            Options.Create(new CoffeeImportOptions()), Mock.Of<IPublicAddressService>(), NullLogger<CoffeeCatalogStore>.Instance);
        var shelf = (await store.RoasterShelfAsync(roaster.PublicSlug!, 0, 9, null, Ct))!;
        var bag = Assert.Single(shelf.Items);
        Assert.Equal("cutout", bag.Image.Presentation); Assert.Equal(.6, bag.Image.AspectRatio);
        Assert.EndsWith(ready.StorageKey, bag.Image.CutoutUrl);
        Assert.EndsWith(key, bag.Image.FallbackUrl);
        Assert.True(shelf.UpdatedAtUtc >= ready.UpdatedAtUtc.AddTicks(-10)); // Product binding was created after the result.
        // A terminal fallback from a later explicit retry changes presentation, never order/version.
        await projection.ApplyAsync(ready with { Status = "Fallback", StorageKey = null, Width = null, Height = null,
            FailureCode = "mask_area", UpdatedAtUtc = ready.UpdatedAtUtc.AddMinutes(1) }, Ct);
        var fallback = (await store.RoasterShelfAsync(roaster.PublicSlug!, 0, 9, shelf.ShelfVersion, Ct))!;
        Assert.Equal("card", fallback.Items[0].Image.Presentation);
        Assert.Null(fallback.Items[0].Image.CutoutUrl);
        Assert.Equal(shelf.ShelfVersion, fallback.ShelfVersion);
        Assert.True(fallback.UpdatedAtUtc > shelf.UpdatedAtUtc);
        // A ready secondary gallery image must not replace the primary pack's fallback.
        var secondaryId = Guid.NewGuid(); var secondaryHash = new string('c', 64);
        var secondaryKey = $"coffees/{secondaryHash}.png";
        var secondary = new CoffeeProductPhoto(secondaryKey, "https://example.com/beans.png", "beans.png", "image/png", 100, secondaryId, 1);
        source.AttachPhoto(secondary); db.Add(secondary); await db.SaveChangesAsync(Ct);
        await projection.ApplyAsync(ready with { MediaPhotoId = secondaryId, SourceKey = secondaryKey,
            StorageKey = CoffeeCutoutIdentity.ObjectKey(secondaryHash, 1, new string('d', 64)) }, Ct);
        Assert.Equal("card", (await store.RoasterShelfAsync(roaster.PublicSlug!, 0, 9, shelf.ShelfVersion, Ct))!.Items[0].Image.Presentation);
        var candidates = await new CoffeeCutoutCandidates(db).ReadAsync(null, 50, Ct);
        var candidate = Assert.Single(candidates, c => c.MediaPhotoId == photoId);
        Assert.Equal(photoId, candidate.MediaPhotoId); Assert.Equal(new[] { product.Id }, candidate.ProductIds);
        var lastId = candidates.Max(c => c.MediaPhotoId);
        Assert.Empty(await new CoffeeCutoutCandidates(db).ReadAsync(lastId, 50, Ct));
        source.Variants.Single().MarkAvailability(CoffeeAvailability.OutOfStock); await db.SaveChangesAsync(Ct);
        Assert.Empty(await new CoffeeCutoutCandidates(db).ReadAsync(null, 50, Ct));
    }
}
