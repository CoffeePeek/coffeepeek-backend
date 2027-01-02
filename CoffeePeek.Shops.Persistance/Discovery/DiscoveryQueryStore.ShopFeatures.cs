using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;
using CoffeePeek.Shops.Persistance.Queries;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Discovery;

public sealed partial class DiscoveryQueryStore
{
    private static string RoasterFeature(Guid id) => $"roaster:{id}";
    private static string DrinkFeature(Guid id) => $"drink:{id}";

    // shortcut: reads the features of every visible shop per request; cache them when the catalogue outgrows a few thousand.
    private async Task<ShopFeatureSpace> ShopFeaturesAsync(Guid[] drinks, CancellationToken ct)
    {
        var shops = db.Shops.AsNoTracking().Where(s => s.Status == CoffeeShopStatus.Active && !s.IsHidden && s.PublicSlug != null);
        var rows = await shops.Select(s => new { s.Id, s.Type, s.CoffeeWave }).ToArrayAsync(ct);
        var features = rows.ToDictionary(s => s.Id, s =>
        {
            var own = new HashSet<string>();
            if (s.Type is { } type) own.Add($"type:{type}");
            if (s.CoffeeWave is { } wave) own.Add($"wave:{wave}");
            return own;
        });
        void Add(Guid shop, string feature) { if (features.TryGetValue(shop, out var own)) own.Add(feature); }

        foreach (var t in await shops.SelectMany(s => s.ShopTags.Where(t => t.Tag!.IsActive), (s, t) => new { s.Id, t.TagId }).ToArrayAsync(ct))
            Add(t.Id, $"tag:{t.TagId}");
        foreach (var m in await shops.SelectMany(s => s.BrewMethods, (s, m) => new { s.Id, MethodId = m.Id }).ToArrayAsync(ct))
            Add(m.Id, $"method:{m.MethodId}");
        foreach (var r in await shops.SelectMany(s => s.Roasters, (s, r) => new { s.Id, RoasterId = r.Id }).ToArrayAsync(ct))
            Add(r.Id, RoasterFeature(r.RoasterId));
        if (drinks.Length > 0)
        {
            var served = from menu in db.ShopMenus.AsNoTracking()
                join item in db.Set<ShopMenuItem>().AsNoTracking() on menu.Id equals item.ShopMenuId
                where item.Availability == MenuItemAvailability.Present && item.DrinkDefinition != null &&
                    item.DrinkDefinition.IsActive && drinks.Contains(item.DrinkDefinitionId)
                select new { menu.CoffeeShopId, item.DrinkDefinitionId };
            foreach (var d in await served.ToArrayAsync(ct)) Add(d.CoffeeShopId, DrinkFeature(d.DrinkDefinitionId));
        }
        return new(features);
    }

    /// <summary>
    /// How well shops new to the user fit their taste. Shops they already saved or visited get nothing: the bonus is for discovery.
    /// </summary>
    private async Task<Func<Guid, double>> ShopAffinityAsync(Guid? userId, CancellationToken ct)
    {
        if (userId is null) return _ => 0;
        var favorites = await db.DiscoveryFavorites.AsNoTracking().Where(f => f.UserId == userId)
            .Select(f => new { f.Kind, f.EntityId }).ToArrayAsync(ct);
        var liked = favorites.Where(f => f.Kind == "coffee_shop").Select(f => f.EntityId)
            .Concat(await OwnedCollectionItems(userId, "coffee_shop").Select(i => i.EntityId).ToArrayAsync(ct))
            .Concat(await CheckInEligibility.LatestRatings(db).Where(r => r.UserId == userId &&
                (r.Rating!.Place + r.Rating.Coffee + r.Rating.Service) / 3m >= 4m).Select(r => r.ShopId!.Value).ToArrayAsync(ct))
            .ToHashSet();
        var roasters = favorites.Where(f => f.Kind == "roaster").Select(f => f.EntityId)
            .Union(await OwnedCollectionItems(userId, "roaster").Select(i => i.EntityId).ToArrayAsync(ct)).ToArray();
        var drinks = favorites.Where(f => f.Kind == "drink").Select(f => f.EntityId).ToArray();
        if (liked.Count == 0 && roasters.Length == 0 && drinks.Length == 0) return _ => 0;

        var known = (await db.CheckIns.AsNoTracking()
            .Where(c => c.UserId == userId && c.ShopId != null && c.DeletedAtUtc == null)
            .Select(c => c.ShopId!.Value).Distinct().ToArrayAsync(ct)).Concat(liked).ToHashSet();
        var features = await ShopFeaturesAsync(drinks, ct);
        var profile = features.Profile(liked, roasters.Select(RoasterFeature).Concat(drinks.Select(DrinkFeature)));
        return shop => known.Contains(shop) ? 0 : features.Affinity(profile, shop);
    }
}
