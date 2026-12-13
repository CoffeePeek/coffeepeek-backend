using System.Security.Cryptography;
using System.Text.Json;
using CoffeePeek.Contract.Dtos.Discovery;
using CoffeePeek.Shared.Domain.PublicAddresses;
using CoffeePeek.Shops.Application.PublicAddresses;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeProductAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Discovery;

public sealed partial class DiscoveryQueryStore
{
    public async Task<PublicShopCoffeeShelf?> ShopCoffeeShelfAsync(string slug, CancellationToken ct)
    {
        if (!PublicSlug.IsValid(slug)) return null;
        var address = await addresses.ResolveAsync(PublicAddressKind.CoffeeShop, slug, ct);
        if (address is null) return null;

        // Recheck identity, visibility and branch stock in one snapshot. Catalog offers establish
        // real pack sizes only; a roaster's online stock is unrelated to stock on this shelf.
        var shelf = await db.Shops.AsNoTracking().AsSingleQuery()
            .Where(s => s.Id == address.EntityId && s.PublicSlug == slug && !s.IsHidden &&
                        s.Status == CoffeeShopStatus.Active)
            .Select(s => new
            {
                s.Id, s.ProfileRevision,
                Items = (from item in db.ShopCoffeeShelfItems
                         join coffee in db.CoffeeProducts on item.CoffeeProductId equals coffee.Id
                         join roaster in db.Roasters on coffee.RoasterId equals roaster.Id
                         where item.ShopId == s.Id && item.IsAvailable &&
                               coffee.Status == CoffeePublicationStatus.Published &&
                               coffee.PublicSlug != null && roaster.PublicSlug != null &&
                               coffee.Sources.Any(source => source.Variants.Any(v => v.WeightGrams == item.WeightGrams))
                         orderby EF.Functions.Collate(coffee.Name.ToLower(), "C"), coffee.Id, item.WeightGrams
                         select new PublicShopCoffeePack(coffee.PublicSlug!, coffee.Name, roaster.Name, item.WeightGrams))
                        .ToArray()
            }).SingleOrDefaultAsync(ct);
        if (shelf is null) return null;

        // Scope the version to this shop even when empty. A profile edit, stock change, or
        // catalog withdrawal must invalidate a pending suggestion against the old snapshot.
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { shelf.Id, slug, shelf.ProfileRevision, shelf.Items });
        return new(Convert.ToHexStringLower(SHA256.HashData(bytes)), shelf.Items);
    }
}
