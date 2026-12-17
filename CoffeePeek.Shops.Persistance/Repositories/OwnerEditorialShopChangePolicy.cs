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

        var relevantIds = shop.ShopTags.Select(x => x.TagId).Concat(change.Baseline.TagIds)
            .Concat(change.Proposed.TagIds).Distinct().ToArray();
        var active = await db.ShopTags.AsNoTracking().Where(tag => tag.IsActive && relevantIds.Contains(tag.Id))
            .Select(tag => new { tag.Id, tag.Slug }).ToArrayAsync(ct);
        var factual = active.Where(tag => OwnerShopTagPolicy.IsFactual(tag.Id, tag.Slug))
            .Select(tag => tag.Id).ToHashSet();
        var editable = active.Select(tag => tag.Id).Except(factual).ToHashSet();
        var current = shop.ShopTags.Select(x => x.TagId).Where(editable.Contains).ToHashSet();

        // Old proposals included offerings that have since become factual. An unchanged
        // snapshot is not an edit: keep the current owner selection, even if it changed.
        // A proposal that actually modifies such an offering must be resubmitted.
        var moved = factual.Where(id => !OwnerShopTagPolicy.IsLegacyFactual(id)).ToHashSet();
        if (!change.Baseline.TagIds.Where(moved.Contains).ToHashSet()
                .SetEquals(change.Proposed.TagIds.Where(moved.Contains)))
            return (409, []);

        if (shop.CoffeeWave != change.Baseline.CoffeeWave ||
            !current.SetEquals(change.Baseline.TagIds.Except(moved)))
            return (409, []);
        var proposed = change.Proposed.TagIds.Except(moved).ToHashSet();
        if (!proposed.IsSubsetOf(editable) ||
            shop.ShopTags.Count - current.Count + proposed.Count > CoffeePeek.Shops.Domain.BusinessConstants.MaxShopTagsPerShop)
            return (400, []);
        return (204, editable);
    }
}
