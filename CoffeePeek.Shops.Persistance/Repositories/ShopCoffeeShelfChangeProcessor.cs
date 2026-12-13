using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Events.Moderation;
using CoffeePeek.Shared.Domain.PublicAddresses;
using CoffeePeek.Shops.Application.Features.CoffeeShop.ShopProfile;
using CoffeePeek.Shops.Application.Features.Discovery;
using CoffeePeek.Shops.Application.Features.Owner.CoffeeShelf;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;
using Wolverine;

namespace CoffeePeek.Shops.Persistance.Repositories;

public sealed class ShopCoffeeShelfChangeProcessor(
    ShopsDbContext db, IDiscoveryQueryStore discovery, IOwnerCoffeeShelfStore store)
{
    public async Task<int> ValidateAsync(Guid id, string slug, ShopCoffeeShelfChange change, CancellationToken ct)
    {
        var shop = await db.Shops.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id && s.PublicSlug == slug, ct);
        return shop == null ? 404 : (await CheckAsync(shop, change, ct)).Status;
    }

    public async Task<ShopCoffeeShelfChangeReceipt> ApplyAsync(ApplyShopCoffeeShelfChangeV1 command,
        IMessageBus bus, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction == null)
            throw new InvalidOperationException("Applying a suggestion requires a transactional outbox.");
        var shop = await db.Shops.FromSql($"""SELECT * FROM "Shops" WHERE "Id" = {command.ShopId} FOR UPDATE""")
            .SingleOrDefaultAsync(ct);
        var previous = await db.ShopCoffeeShelfChangeReceipts.AsNoTracking()
            .SingleOrDefaultAsync(x => x.RequestId == command.RequestId, ct);
        if (previous != null)
        {
            if (previous.ShopId != command.ShopId || previous.ReviewerId != command.ReviewerId)
                throw new InvalidOperationException("Shelf request scope mismatch.");
            return previous;
        }

        string? rejection = "This branch is no longer available. Review its current shelf.";
        if (shop != null)
        {
            var (status, packs) = await CheckAsync(shop, command.Change, ct);
            if (status == 204)
            {
                var current = await db.ShopCoffeeShelfItems.Where(i => i.ShopId == shop.Id).ToArrayAsync(ct);
                foreach (var (pack, available) in packs)
                {
                    var existing = current.SingleOrDefault(i =>
                        i.CoffeeProductId == pack.Id && i.WeightGrams == pack.WeightGrams);
                    if (existing != null) existing.SetAvailability(available);
                    else db.ShopCoffeeShelfItems.Add(new(shop.Id, pack.Id, pack.WeightGrams, available));
                }
                shop.AdvanceProfileRevision();
                await bus.PublishAsync(new ShopProfileCacheInvalidationRequested(shop.Id));
                rejection = null;
            }
            else if (status == 409) rejection = "The shelf changed. Reload the shelf and submit a new suggestion.";
            else if (status == 400) rejection = "Invalid or withdrawn packs. Check the current catalog and shelf.";
        }

        // PostgreSQL timestamps are microsecond-precise. Return byte-equivalent receipts on replay.
        var now = DateTime.UtcNow;
        var completed = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
        var receipt = new ShopCoffeeShelfChangeReceipt(
            command.RequestId, command.ShopId, command.ReviewerId, rejection, completed);
        if (rejection is null)
            db.AppliedShopChangeRequests.Add(AppliedShopChangeRequest.Create(
                command.RequestId, command.ShopId, command.ReviewerId, completed));
        db.ShopCoffeeShelfChangeReceipts.Add(receipt);
        return receipt;
    }

    private async Task<(int Status, (ShopCoffeePack Pack, bool Available)[] Packs)> CheckAsync(
        CoffeeShop shop, ShopCoffeeShelfChange change, CancellationToken ct)
    {
        if (shop.IsHidden || shop.Status != CoffeeShopStatus.Active || shop.PublicSlug == null) return (404, []);
        if (change.Items is not { Length: > 0 and <= 100 } ||
            change.Items.Any(x => x == null || !PublicSlug.IsValid(x.CoffeeSlug) || x.WeightGrams is <= 0 or > 100000) ||
            change.Items.DistinctBy(x => (x.CoffeeSlug, x.WeightGrams)).Count() != change.Items.Length)
            return (400, []);

        // Under the apply transaction the branch is locked before the requested product and variant rows.
        // On submission this same read is advisory only; eligibility is always rechecked under lock.
        var catalog = await store.PublishedPacksAsync(change.Items, ct);
        var shelf = await discovery.ShopCoffeeShelfAsync(shop.PublicSlug, ct);
        if (shelf == null) return (404, []);
        if (shelf.ShelfVersion != change.ShelfVersion) return (409, []);
        if (catalog.Length != change.Items.Length) return (400, []);
        var ids = catalog.Select(x => x.Id).Distinct().ToArray();
        if (await db.CoffeeProducts.CountAsync(p => ids.Contains(p.Id) &&
            db.Roasters.Any(r => r.Id == p.RoasterId && r.PublicSlug != null), ct) != ids.Length)
            return (400, []);
        var stock = await db.ShopCoffeeShelfItems.Where(i => i.ShopId == shop.Id)
            .Select(i => new { i.CoffeeProductId, i.WeightGrams }).ToArrayAsync(ct);
        var count = stock.Length;
        var packs = new List<(ShopCoffeePack, bool)>();
        foreach (var item in change.Items)
        {
            if (shelf.Items.Any(x => x.CoffeeSlug == item.CoffeeSlug && x.WeightGrams == item.WeightGrams)
                == item.IsAvailable) return (400, []);
            var pack = catalog.Single(x => x.Slug == item.CoffeeSlug && x.WeightGrams == item.WeightGrams);
            if (!stock.Any(x => x.CoffeeProductId == pack.Id && x.WeightGrams == pack.WeightGrams)) count++;
            packs.Add((pack, item.IsAvailable));
        }

        if (count > 100) return (400, []);
        return (204, packs.ToArray());
    }
}
