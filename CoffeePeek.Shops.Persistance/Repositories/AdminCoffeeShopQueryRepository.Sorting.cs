using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Persistance.Queries;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Repositories;

public partial class AdminCoffeeShopQueryRepository
{
    private sealed class AdminShopHit
    {
        public CoffeeShop Shop { get; set; } = null!;
        public decimal Rating { get; set; }
        public double? Distance { get; set; }
    }

    private IQueryable<AdminShopHit> WithMetrics(IQueryable<CoffeeShop> shops, AdminCoffeeShopListOptions options)
    {
        var latitude = (double)(options.Latitude ?? 0);
        var longitude = (double)(options.Longitude ?? 0);
        var hasOrigin = options.Latitude.HasValue && options.Longitude.HasValue;
        var hits = shops.Select(s => new AdminShopHit
        {
            Shop = s,
            Distance = hasOrigin && s.Location.Latitude.HasValue && s.Location.Longitude.HasValue
                ? 12742000 * Math.Asin(Math.Sqrt(Math.Min(1.0,
                    Math.Pow(Math.Sin(((double)s.Location.Latitude.Value - latitude) * Math.PI / 360), 2) +
                    Math.Cos(latitude * Math.PI / 180) * Math.Cos((double)s.Location.Latitude.Value * Math.PI / 180) *
                    Math.Pow(Math.Sin(((double)s.Location.Longitude.Value - longitude) * Math.PI / 360), 2))))
                : null
        });
        if (options.MinRating is null && options.SortBy != "rating") return hits;
        var ratings = CheckInEligibility.LatestRatings(dbContext)
            .Select(c => new { c.ShopId, Value = (c.Rating!.Place + c.Rating.Coffee + c.Rating.Service) / 3m })
            .GroupBy(c => c.ShopId)
            .Select(g => new { ShopId = g.Key, Rating = (decimal?)g.Average(c => c.Value) });
        return from h in hits
            join r in ratings on (Guid?)h.Shop.Id equals r.ShopId into matches
            from r in matches.DefaultIfEmpty()
            select new AdminShopHit { Shop = h.Shop, Distance = h.Distance, Rating = r.Rating ?? 0 };
    }

    private static IOrderedQueryable<AdminShopHit> SortShops(IQueryable<AdminShopHit> hits, AdminCoffeeShopListOptions options)
    {
        var descending = options.SortDirection == "desc";
        return options.SortBy switch
        {
            "name" => descending
                ? hits.OrderByDescending(h => h.Shop.Name.ToLower().Replace("ё", "е"))
                : hits.OrderBy(h => h.Shop.Name.ToLower().Replace("ё", "е")),
            "coffeeFocus" => descending
                ? hits.OrderBy(h => h.Shop.Type == null).ThenByDescending(h => h.Shop.Type)
                : hits.OrderBy(h => h.Shop.Type == null).ThenBy(h => h.Shop.Type),
            "dataCompletenessScore" => descending
                ? hits.OrderByDescending(h => h.Shop.DataCompletenessScore)
                : hits.OrderBy(h => h.Shop.DataCompletenessScore),
            "status" => descending ? hits.OrderByDescending(h => h.Shop.Status) : hits.OrderBy(h => h.Shop.Status),
            "rating" => descending ? hits.OrderByDescending(h => h.Rating) : hits.OrderBy(h => h.Rating),
            "distance" => descending
                ? hits.OrderBy(h => h.Distance == null).ThenByDescending(h => h.Distance)
                : hits.OrderBy(h => h.Distance == null).ThenBy(h => h.Distance),
            _ => descending ? hits.OrderByDescending(h => h.Shop.CreatedAtUtc) : hits.OrderBy(h => h.Shop.CreatedAtUtc)
        };
    }
}
