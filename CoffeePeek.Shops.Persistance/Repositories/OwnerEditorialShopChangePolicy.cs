using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.ShopTagAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Repositories;

/// <summary>One validation policy shared by the submission preflight and the approved-change consumer.</summary>
public static class OwnerEditorialShopChangePolicy
{
    public static async Task<(int Status, HashSet<Guid> EditableTagIds)> CheckAsync(
        ShopsDbContext db, CoffeeShop? shop, Guid ownerId, OwnerEditorialShopChange? change, CancellationToken ct)
    {
        if (shop is null || ownerId == Guid.Empty || shop.OwnerUserId != ownerId)
            return (404, []);
        if (change is null || !change.IsValid())
            return (400, []);

        var relevantIds = shop.ShopTags.Select(x => x.TagId).Concat(change.Proposed.TagIds).Distinct().ToArray();
        var activeIds = await db.ShopTags.AsNoTracking().Where(tag => tag.IsActive && relevantIds.Contains(tag.Id))
            .Select(tag => tag.Id).ToArrayAsync(ct);
        var editable = activeIds.Where(id => !OwnerShopTagPolicy.IsFactual(id)).ToHashSet();
        var current = shop.ShopTags.Select(x => x.TagId).Where(editable.Contains).ToHashSet();

        if (shop.CoffeeWave != change.Baseline.CoffeeWave || !current.SetEquals(change.Baseline.TagIds))
            return (409, []);
        if (!change.Proposed.TagIds.All(editable.Contains) ||
            shop.ShopTags.Count - current.Count + change.Proposed.TagIds.Count > CoffeePeek.Shops.Domain.BusinessConstants.MaxShopTagsPerShop)
            return (400, []);
        return (204, editable);
    }
}
