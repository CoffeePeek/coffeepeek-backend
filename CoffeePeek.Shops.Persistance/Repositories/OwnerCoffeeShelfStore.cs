using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Shops.Application.Features.Owner.CoffeeShelf;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeProductAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Repositories;

public sealed class OwnerCoffeeShelfStore(ShopsDbContext db) : IOwnerCoffeeShelfStore
{
    public Task<OwnerCoffeeShelfDto?> ReadAsync(Guid shopId, Guid ownerId, CancellationToken ct) =>
        ReadShelfAsync(db.Shops.Where(s => s.Id == shopId && s.OwnerUserId == ownerId), ct);

    public Task<OwnerCoffeeShelfDto?> ReadForAdminAsync(Guid shopId, CancellationToken ct) =>
        ReadShelfAsync(db.Shops.Where(s => s.Id == shopId), ct);

    private Task<OwnerCoffeeShelfDto?> ReadShelfAsync(IQueryable<CoffeeShop> shops, CancellationToken ct) =>
        shops.AsNoTracking().AsSingleQuery()
            .Select(s => new OwnerCoffeeShelfDto(s.ProfileRevision,
                (from item in db.ShopCoffeeShelfItems
                 join coffee in db.CoffeeProducts on item.CoffeeProductId equals coffee.Id
                 where item.ShopId == s.Id && coffee.Status == CoffeePublicationStatus.Published &&
                       coffee.PublicSlug != null &&
                       coffee.Sources.Any(source => source.Variants.Any(v => v.WeightGrams == item.WeightGrams))
                 orderby EF.Functions.Collate(coffee.PublicSlug!, "C"), item.WeightGrams
                 select new OwnerCoffeeShelfItemDto(coffee.PublicSlug!, coffee.Name, item.WeightGrams, item.IsAvailable))
                .ToArray()))
            .SingleOrDefaultAsync(ct);

    public Task<CoffeeShop?> LockShopAsync(Guid shopId, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Replacing a shop shelf requires a transaction.");
        return db.Shops.FromSql($"""SELECT * FROM "Shops" WHERE "Id" = {shopId} FOR UPDATE""")
            .SingleOrDefaultAsync(ct);
    }

    public Task<CoffeeShop?> LockOwnedShopAsync(Guid shopId, Guid ownerId, CancellationToken ct)
    {
        // Serialize replacements before touching children, including competing first inserts.
        // Ownership transfers update this same row. The lock lasts through Wolverine's outbox commit.
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Replacing a shop shelf requires a transaction.");
        return db.Shops.FromSql($"""
            SELECT * FROM "Shops" WHERE "Id" = {shopId} AND "OwnerUserId" = {ownerId} FOR UPDATE
            """).SingleOrDefaultAsync(ct);
    }

    public async Task<ShopCoffeePack[]> PublishedPacksAsync(ShopCoffeeShelfSelection[] items, CancellationToken ct)
    {
        if (items.Length == 0) return [];
        var slugs = items.Select(x => x.CoffeeSlug).ToArray();
        var weights = items.Select(x => x.WeightGrams).ToArray();
        // Lock matching catalog rows for validation only. Different grinds/sellers of one
        // weight identify one pack here; online availability/price are not branch stock.
        var packs = await db.Database.SqlQuery<ShopCoffeePack>($"""
            SELECT p."Id", p."Slug", p."Name", v."WeightGrams"
            FROM unnest({slugs}::text[], {weights}::integer[]) AS wanted(slug, grams)
            JOIN "CoffeeProducts" p ON p."Slug" = wanted.slug AND p."Status" = 'Published'
            JOIN "CoffeeProductSources" s ON s."CoffeeProductId" = p."Id"
            JOIN "CoffeeVariants" v ON v."CoffeeProductSourceId" = s."Id" AND v."WeightGrams" = wanted.grams
            ORDER BY p."Id", v."Id" FOR SHARE OF p, s, v
            """).ToArrayAsync(ct);
        return packs.Distinct().ToArray();
    }

    public async Task<bool> ReplaceAsync(Guid shopId, IReadOnlyDictionary<(Guid ProductId, int Weight), bool> next,
        CancellationToken ct)
    {
        var current = await db.ShopCoffeeShelfItems.Where(x => x.ShopId == shopId).ToArrayAsync(ct);
        var remaining = new Dictionary<(Guid ProductId, int Weight), bool>(next);
        var changed = false;
        foreach (var item in current)
        {
            if (!remaining.Remove((item.CoffeeProductId, item.WeightGrams), out var available))
                db.ShopCoffeeShelfItems.Remove(item);
            else if (item.IsAvailable != available)
                item.SetAvailability(available);
            else
                continue;
            changed = true;
        }
        foreach (var (key, available) in remaining)
            db.ShopCoffeeShelfItems.Add(new(shopId, key.ProductId, key.Weight, available));
        return changed || remaining.Count > 0;
    }
}
