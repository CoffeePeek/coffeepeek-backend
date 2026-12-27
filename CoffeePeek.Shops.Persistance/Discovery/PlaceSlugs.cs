using CoffeePeek.Shared.Domain.PublicAddresses;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Discovery;

/// <summary>
/// Finds shops and roasters by current slug, hidden ones too, so an owner can still remove a place that left the
/// catalogue. Callers check visibility before they add one.
/// </summary>
internal static class PlaceSlugs
{
    internal static async Task<Guid> FindAsync(ShopsDbContext db, string kind, string slug, CancellationToken ct) =>
        (await FindAsync(db, kind, [slug], ct)).GetValueOrDefault(slug);

    internal static Task<Dictionary<string, Guid>> FindAsync(ShopsDbContext db, string kind, string[] slugs, CancellationToken ct) =>
        kind == "coffee_shop" ? FindAsync<CoffeeShop>(db, slugs, ct) : FindAsync<Roaster>(db, slugs, ct);

    private static async Task<Dictionary<string, Guid>> FindAsync<T>(ShopsDbContext db, string[] slugs, CancellationToken ct)
        where T : class, IPublicSlugOwner
    {
        if (slugs.Length == 0) return [];
        return await db.Set<T>().AsNoTracking().Where(place => slugs.Contains(place.PublicSlug!))
            .Select(place => new { Slug = place.PublicSlug!, place.Id })
            .ToDictionaryAsync(place => place.Slug, place => place.Id, StringComparer.Ordinal, ct);
    }
}
