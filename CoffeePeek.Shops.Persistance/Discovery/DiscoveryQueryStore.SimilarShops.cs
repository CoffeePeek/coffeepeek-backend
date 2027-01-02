using CoffeePeek.Contract.Dtos.Discovery;
using CoffeePeek.Shared.Domain.PublicAddresses;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Discovery;

public sealed partial class DiscoveryQueryStore
{
    private const int SimilarShopsLimit = 6;
    private const double MinimumSimilarity = 0.3;
    // About one telling feature, or several common ones: two nearly empty cards are not similar because both serve espresso.
    private const double MinimumSharedEvidence = 1;

    public async Task<SimilarCoffeeShops?> SimilarShopsAsync(string slug, Guid? userId, CancellationToken ct)
    {
        if (!PublicSlug.IsValid(slug)) return null;
        var source = await db.Shops.AsNoTracking()
            .Where(s => s.PublicSlug == slug && !s.IsHidden && s.Status == CoffeeShopStatus.Active)
            .Select(s => new { s.Id, s.Name, s.Location.CityId, s.Location.Latitude, s.Location.Longitude }).SingleOrDefaultAsync(ct);
        if (source is null) return null;

        var nearby = new ShopFilters
        {
            Origin = source is { Latitude: { } latitude, Longitude: { } longitude }
                ? new() { Latitude = latitude, Longitude = longitude } : null
        };
        var (hits, _, _, _, now) = await MatchShopsAsync("", nearby, userId, ct);
        var candidates = await hits.Where(h => h.Shop.Id != source.Id && h.Shop.Location.CityId == source.CityId)
            .OrderBy(h => h.Shop.Name).ThenBy(h => h.Shop.PublicSlug)
            .Select(h => new { h.Shop.Id, h.Shop.Name, h.Rating, h.RatingCount, h.Distance }).ToArrayAsync(ct);
        var features = await ShopFeaturesAsync([], ct);
        var profile = features.Profile([source.Id], []);
        var ranked = candidates.Where(c => !SameChain(c.Name, source.Name) &&
                features.SharedEvidence(source.Id, c.Id) >= MinimumSharedEvidence)
            .Select(c => (Shop: c, Similarity: features.Affinity(profile, c.Id)))
            .Where(c => c.Similarity >= MinimumSimilarity)
            .OrderByDescending(c => 0.6 * c.Similarity + 0.25 * Quality(c.Shop.Rating, c.Shop.RatingCount) + 0.15 * Proximity(c.Shop.Distance));

        var places = new List<ShopPlace>();
        var names = new List<string>();
        foreach (var (shop, _) in ranked)
        {
            if (names.Any(n => SameChain(n, shop.Name))) continue;
            names.Add(shop.Name);
            places.Add(new(shop.Id, shop.Rating, shop.Distance));
            if (places.Count == SimilarShopsLimit) break;
        }
        return new() { Items = await ShopCardsAsync(places.ToArray(), null, userId, now, ct) };
    }

    // Branches have no shared identity, only names such as "Varka" and "Varka coffee".
    private static bool SameChain(string first, string second)
    {
        var (a, b) = (first.Trim() + " ", second.Trim() + " ");
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
    }
}
