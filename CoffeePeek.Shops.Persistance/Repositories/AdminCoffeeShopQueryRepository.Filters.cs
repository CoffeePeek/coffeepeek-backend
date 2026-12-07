using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.DiscoveryAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Repositories;

public partial class AdminCoffeeShopQueryRepository
{
    private IQueryable<CoffeeShop> FilterShops(IQueryable<CoffeeShop> query, AdminCoffeeShopListOptions f)
    {
        if (f.CityId is { } city) query = query.Where(s => s.Location.CityId == city);
        if (f.CoffeeWave is { } wave) query = query.Where(s => s.CoffeeWave == wave);
        if (f.Type is { } type) query = query.Where(s => s.Type == type);
        if (f.PriceRange is { } price) query = query.Where(s => s.PriceRange == price);
        if (f.IsHidden is { } hidden) query = query.Where(s => s.IsHidden == hidden);
        if (f.MinCompleteness is { } score) query = query.Where(s => s.DataCompletenessScore >= score);
        if (f.HasPhotos is { } photos) query = query.Where(s => s.ShopPhotos.Any() == photos);
        if (f.EquipmentIds.Length > 0) query = query.Where(s => s.ShopEquipments.Any(e => f.EquipmentIds.Contains(e.EquipmentId)));
        if (f.BeanIds.Length > 0) query = query.Where(s => s.CoffeeBeans.Any(b => f.BeanIds.Contains(b.Id)));
        if (f.RoasterIds.Length > 0) query = query.Where(s => s.Roasters.Any(r => f.RoasterIds.Contains(r.Id)));
        if (f.BrewMethodIds.Length > 0) query = query.Where(s => s.BrewMethods.Any(b => f.BrewMethodIds.Contains(b.Id)));
        foreach (var tag in f.TagIds.Distinct()) query = query.Where(s => s.ShopTags.Any(t => t.TagId == tag));
        if (f.VisitedOnly) query = query.Where(s => dbContext.CheckIns.Any(c =>
            c.ShopId == s.Id && c.UserId == f.ViewerUserId && c.DeletedAtUtc == null));
        if (f.FavoritesOnly)
        {
            var collectionItems = from c in dbContext.SavedCollections.AsNoTracking()
                join i in dbContext.Set<SavedCollectionItem>().AsNoTracking() on c.Id equals i.CollectionId
                where c.OwnerId == f.ViewerUserId && c.RevokedAtUtc == null && i.Kind == "coffee_shop"
                select i;
            query = query.Where(s => dbContext.DiscoveryFavorites.Any(v =>
                v.EntityId == s.Id && v.UserId == f.ViewerUserId && v.Kind == "coffee_shop") ||
                collectionItems.Any(i => i.EntityId == s.Id));
        }

        var now = DateTime.UtcNow;
        if (f.IsNew is { } isNew) query = query.Where(s => s.IsNew == isNew);
        if (f.IsOpen is { } isOpen)
        {
            var day = now.DayOfWeek;
            var previous = day == DayOfWeek.Sunday ? DayOfWeek.Saturday : day - 1;
            var time = now.TimeOfDay;
            var open = query.Where(s => s.Status == CoffeeShopStatus.Active && s.Schedules.Any() && (
                s.Schedules.Any(d => d.DayOfWeek == day && !d.IsClosed && d.Intervals.Any(i =>
                    i.CloseTime >= i.OpenTime && time >= i.OpenTime && time <= i.CloseTime ||
                    i.CloseTime < i.OpenTime && time >= i.OpenTime)) ||
                s.Schedules.Any(d => d.DayOfWeek == previous && !d.IsClosed && d.Intervals.Any(i =>
                    i.CloseTime < i.OpenTime && time <= i.CloseTime))));
            query = isOpen ? open : query.Where(s => s.Status != CoffeeShopStatus.Active ||
                s.Schedules.Any() && !open.Any(o => o.Id == s.Id));
        }
        return query;
    }
}
