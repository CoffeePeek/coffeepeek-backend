using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Moderation.Domain.Aggregates;
using CoffeePeek.Moderation.Domain.Aggregates.MenuDraftAggregate;

namespace CoffeeShop.Moderation.Persistence.Repositories;

public partial class QueryModerationShopRepository
{
    // Keep the new-submission window aligned with Shops.BusinessConstants.ItNewEntityInDays.
    private const int NewSubmissionDays = 30;

    private static IQueryable<ModerationShop> FilterShops(
        IQueryable<ModerationShop> query, ModerationShopListOptions options, DateTime now)
    {
        if (options.CoffeeWave is { } wave) query = query.Where(s => s.CoffeeWave == wave);
        if (options.CityId.HasValue) query = query.Where(s => s.CityId == options.CityId);
        if (options.PriceRange.HasValue) query = query.Where(s => s.PriceRange == options.PriceRange);
        if (options.EquipmentIds.Length > 0)
            query = query.Where(s => s.ModerationShopEquipments.Any(e => options.EquipmentIds.Contains(e.EquipmentId)));
        if (options.BeanIds.Length > 0)
            query = query.Where(s => s.ModerationCoffeeBeanShops.Any(b => options.BeanIds.Contains(b.CoffeeBeanId)));
        if (options.RoasterIds.Length > 0)
            query = query.Where(s => s.ModerationRoasterShops.Any(r => options.RoasterIds.Contains(r.RoasterId)));
        if (options.BrewMethodIds.Length > 0)
            query = query.Where(s => s.ModerationShopBrewMethods.Any(b => options.BrewMethodIds.Contains(b.BrewMethodId)));
        if (options.HasPhotos.HasValue)
            query = options.HasPhotos.Value ? query.Where(s => s.ShopPhotos.Any()) : query.Where(s => !s.ShopPhotos.Any());
        if (options.IsNew.HasValue)
        {
            var cutoff = now.AddDays(-NewSubmissionDays);
            query = options.IsNew.Value ? query.Where(s => s.CreatedAtUtc >= cutoff) : query.Where(s => s.CreatedAtUtc < cutoff);
        }
        if (options.IsOpen.HasValue)
        {
            var day = now.DayOfWeek;
            var previous = day == DayOfWeek.Sunday ? DayOfWeek.Saturday : day - 1;
            var time = now.TimeOfDay;
            var open = query.Where(s => s.Schedules.Any() && (
                s.Schedules.Any(d => d.DayOfWeek == day && !d.IsClosed && d.Intervals.Any(i =>
                    i.CloseTime >= i.OpenTime && time >= i.OpenTime && time <= i.CloseTime ||
                    i.CloseTime < i.OpenTime && time >= i.OpenTime)) ||
                s.Schedules.Any(d => d.DayOfWeek == previous && !d.IsClosed &&
                    d.Intervals.Any(i => i.CloseTime < i.OpenTime && time <= i.CloseTime))));
            query = options.IsOpen.Value ? open : query.Where(s => s.Schedules.Any() && !open.Any(o => o.Id == s.Id));
        }
        return query;
    }

    private static IQueryable<ModerationShopListRow> ProjectRows(IQueryable<ModerationShop> shops, ModerationShopListOptions options)
    {
        var latitude = (double)(options.Latitude ?? 0);
        var longitude = (double)(options.Longitude ?? 0);
        var hasOrigin = options.Latitude.HasValue && options.Longitude.HasValue;
        return shops.Select(s => new ModerationShopListRow
        {
            Shop = s,
            // Mirrors ModerationShopCompleteness.Calculate using SQL-translatable predicates.
            Completeness = (s.ShopPhotos.Any() ? 15 : 0)
                + (s.Menu != null && (s.Menu.Items.Any(i => i.Availability == (int)MenuDraftAvailability.Present) || s.Menu.Photos.Any()) ? 15 : 0)
                + (s.Schedules.Any() ? 15 : 0)
                + (s.ModerationRoasterShops.Any() ? 5 : 0)
                + (s.ModerationShopBrewMethods.Any() ? 5 : 0)
                + (s.ModerationCoffeeBeanShops.Any() ? 5 : 0)
                + (s.ModerationShopEquipments.Any() ? 5 : 0)
                + (s.Contact != null && !string.IsNullOrWhiteSpace(s.Contact.InstagramLink) ? 5 : 0)
                + (s.Contact != null && !string.IsNullOrWhiteSpace(s.Contact.PhoneNumber) ? 5 : 0)
                + (s.Contact != null && !string.IsNullOrWhiteSpace(s.Contact.SiteLink) ? 5 : 0),
            Distance = hasOrigin && s.Location != null && s.Location.Latitude.HasValue && s.Location.Longitude.HasValue
                ? 12742000 * Math.Asin(Math.Sqrt(Math.Min(1.0,
                    Math.Pow(Math.Sin(((double)s.Location.Latitude.Value - latitude) * Math.PI / 360), 2)
                    + Math.Cos(latitude * Math.PI / 180) * Math.Cos((double)s.Location.Latitude.Value * Math.PI / 180)
                    * Math.Pow(Math.Sin(((double)s.Location.Longitude.Value - longitude) * Math.PI / 360), 2))))
                : null
        });
    }

    private static IOrderedQueryable<ModerationShopListRow> OrderRows(
        IQueryable<ModerationShopListRow> rows, ModerationShopListOptions options)
    {
        var descending = options.SortDirection == "desc";
        return options.SortBy switch
        {
            "name" => descending ? rows.OrderByDescending(r => r.Shop.Name.ToLower()) : rows.OrderBy(r => r.Shop.Name.ToLower()),
            "address" => descending
                ? rows.OrderBy(r => r.Shop.Location == null).ThenByDescending(r => r.Shop.Location == null ? "" : r.Shop.Location.Address.ToLower())
                : rows.OrderBy(r => r.Shop.Location == null).ThenBy(r => r.Shop.Location == null ? "" : r.Shop.Location.Address.ToLower()),
            "description" => descending
                ? rows.OrderBy(r => r.Shop.Description == null).ThenByDescending(r => (r.Shop.Description ?? "").ToLower())
                : rows.OrderBy(r => r.Shop.Description == null).ThenBy(r => (r.Shop.Description ?? "").ToLower()),
            "dataCompletenessScore" => descending ? rows.OrderByDescending(r => r.Completeness) : rows.OrderBy(r => r.Completeness),
            "status" => descending ? rows.OrderByDescending(r => r.Shop.ModerationStatus) : rows.OrderBy(r => r.Shop.ModerationStatus),
            "distance" => descending
                ? rows.OrderBy(r => r.Distance == null).ThenByDescending(r => r.Distance)
                : rows.OrderBy(r => r.Distance == null).ThenBy(r => r.Distance),
            _ => descending ? rows.OrderByDescending(r => r.Shop.CreatedAtUtc) : rows.OrderBy(r => r.Shop.CreatedAtUtc)
        };
    }
}
