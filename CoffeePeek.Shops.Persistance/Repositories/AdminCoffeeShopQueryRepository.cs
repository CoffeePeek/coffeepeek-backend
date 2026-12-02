using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Repositories;

public partial class AdminCoffeeShopQueryRepository(ShopsDbContext dbContext) : IAdminCoffeeShopQueryRepository
{
    public async Task<(IReadOnlyList<CoffeeShop> Items, int TotalCount)> GetPagedAsync(
        int page,
        int pageSize,
        string? search,
        CoffeeShopStatus? status,
        CancellationToken ct = default,
        bool? importedFromFile = null,
        AdminCoffeeShopListOptions? options = null)
    {
        options ??= new();
        var query = dbContext.Shops.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = string.Join(" ", search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                .ToLowerInvariant().Replace('ё', 'е');
            query = query.Where(s =>
                s.Name.ToLower().Replace("ё", "е").Contains(term) ||
                s.Location.Address.ToLower().Replace("ё", "е").Contains(term));
        }

        if (status.HasValue)
            query = query.Where(s => s.Status == status.Value);

        if (importedFromFile == true)
            query = query.Where(s => s.ImportedFromFileAt != null);
        else if (importedFromFile == false)
            query = query.Where(s => s.ImportedFromFileAt == null);

        query = FilterShops(query, options);
        var hits = WithMetrics(query, options);
        if (options.MinRating is { } minRating) hits = hits.Where(h => h.Rating >= minRating);
        if (options.RadiusKm is { } radius) hits = hits.Where(h => h.Distance != null && h.Distance <= (double)radius * 1000);

        var totalCount = await hits.CountAsync(ct);
        var ids = await SortShops(hits, options).ThenBy(h => h.Shop.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(h => h.Shop.Id).ToArrayAsync(ct);
        // Hydrate only the globally ordered page, preserving that order across split collection queries.
        var rows = await WithAdminCollections(dbContext.Shops.AsNoTracking().Where(s => ids.Contains(s.Id)))
            .ToDictionaryAsync(s => s.Id, ct);
        var items = ids.Select(id => rows[id]).ToArray();

        return (items, totalCount);
    }

    public async Task<IReadOnlyList<CoffeeShop>> GetByOwnerUserIdAsync(Guid ownerUserId, CancellationToken ct = default)
    {
        return await WithAdminCollections(dbContext.Shops
                .AsNoTracking()
                .Where(s => s.OwnerUserId == ownerUserId))
            .OrderBy(s => s.Name)
            .ThenBy(s => s.Id)
            .ToListAsync(ct);
    }

    private static IQueryable<CoffeeShop> WithAdminCollections(IQueryable<CoffeeShop> query) =>
        query
            .Include(s => s.ShopPhotos)
            .Include(s => s.ShopTags)
            .Include(s => s.ShopEquipments).ThenInclude(a => a.Equipment)
            .Include(s => s.CoffeeBeans)
            .Include(s => s.Roasters)
            .Include(s => s.BrewMethods)
            // A single join across these sibling collections would multiply rows and can
            // turn a small page into a very large SQL result. Split queries stay bounded
            // by the number of collections, not by the number of shops on the page.
            .AsSplitQuery();
}
