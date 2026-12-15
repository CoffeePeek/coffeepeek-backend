using CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Repositories;

public class QueryShopMenuRepository(ShopsDbContext dbContext) : IQueryShopMenuRepository
{
    public async Task<(bool IsOwned, ShopMenu? Menu)> GetForOwnerAsync(Guid shopId, Guid ownerId, CancellationToken ct)
    {
        var owned = dbContext.Shops.Where(shop => shop.Id == shopId && shop.OwnerUserId == ownerId);
        var menu = await dbContext.ShopMenus.AsNoTracking()
            .Where(m => m.CoffeeShopId == shopId && owned.Any())
            .Include(m => m.Items).ThenInclude(i => i.DrinkDefinition)
            .Include(m => m.Photos)
            .AsSingleQuery()
            .SingleOrDefaultAsync(ct);
        return (menu is not null || await owned.AnyAsync(ct), menu);
    }

    public Task<ShopMenu?> GetByShopIdAsync(Guid shopId, CancellationToken ct = default) =>
        dbContext.ShopMenus
            .AsNoTracking()
            .Include(m => m.Items)
            .ThenInclude(i => i.DrinkDefinition)
            .Include(m => m.Photos)
            .AsSplitQuery()
            .FirstOrDefaultAsync(m => m.CoffeeShopId == shopId, ct);
}
