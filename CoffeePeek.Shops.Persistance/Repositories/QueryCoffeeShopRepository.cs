using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Repositories;

public class QueryCoffeeShopRepository(ShopsDbContext dbContext) : IQueryCoffeeShopRepository
{
    public async Task<(decimal Latitude, decimal Longitude)?> GetCoordinatesAsync(Guid id, CancellationToken ct = default)
    {
        var location = await dbContext.Shops.AsNoTracking().Where(s => s.Id == id && s.Location != null)
            .Select(s => new { s.Location!.Latitude, s.Location.Longitude }).SingleOrDefaultAsync(ct);
        return location is { Latitude: { } lat, Longitude: { } lon } ? (lat, lon) : null;
    }

    private readonly DbSet<CoffeeShop> _repository = dbContext.Shops;
    
    public async Task<bool> IsDuplicateForCreateAsync(Guid cityId, string name, string address, CancellationToken ct)
    {
        // Wolverine owns the transaction. Serialize concurrent manual submissions for this city.
        if (dbContext.Database.IsNpgsql())
        {
            if (dbContext.Database.CurrentTransaction is null)
                throw new InvalidOperationException("Creating a shop requires a transaction.");
            var key = $"manual-shop:{cityId}";
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
        }

        return await dbContext.Shops.AsNoTracking().AnyAsync(s => s.Location != null &&
            s.Location.CityId == cityId && s.Name.Trim().ToLower() == name.ToLower() &&
            s.Location.Address.Trim().ToLower() == address.ToLower(), ct);
    }

    public void Add(CoffeeShop shop)
    {
        AttachCatalogReferencesAsUnchanged(shop);
        _repository.Add(shop);
    }

    private void AttachCatalogReferencesAsUnchanged(CoffeeShop shop)
    {
        foreach (var brewMethod in shop.BrewMethods)
            dbContext.Entry(brewMethod).State = EntityState.Unchanged;

        foreach (var roaster in shop.Roasters)
            dbContext.Entry(roaster).State = EntityState.Unchanged;

        foreach (var coffeeBean in shop.CoffeeBeans)
            dbContext.Entry(coffeeBean).State = EntityState.Unchanged;

        foreach (var equipment in shop.Equipments)
            dbContext.Entry(equipment).State = EntityState.Unchanged;
    }

    public Task<bool> Exists(Guid id, CancellationToken ct = default)
    {
        return _repository.AnyAsync(x => x.Id == id, ct);
    }

    public Task<Guid?> GetCityIdAsync(Guid id, CancellationToken ct = default) =>
        _repository.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => (Guid?)x.Location.CityId)
            .FirstOrDefaultAsync(ct);

    public Task<bool> ExistsByModerationId(Guid id, CancellationToken ct = default)
    {
        return _repository.AnyAsync(x => x.ModerationId == id, ct);
    }

    public Task<Guid?> GetIdByModerationId(Guid id, CancellationToken ct = default)
    {
        return _repository
            .AsNoTracking()
            .Where(x => x.ModerationId == id)
            .Select(x => (Guid?)x.Id)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<Dictionary<Guid, string>> GetShopNamesByIdsAsync(IEnumerable<Guid> shopIds, CancellationToken ct = default)
    {
        var shopIdList = shopIds.ToList();
        
        var shops = await _repository
            .AsNoTracking()
            .Where(s => shopIdList.Contains(s.Id))
            .Select(s => new { s.Id, s.Name })
            .ToListAsync(ct);

        return shops.ToDictionary(s => s.Id, s => s.Name);
    }

    public async Task<HashSet<Guid>> GetShopIdsByCityIdAsync(Guid cityId, CancellationToken ct = default)
    {
        var shopIds = await _repository
            .AsNoTracking()
            .Where(s => s.Location.CityId == cityId)
            .Select(s => s.Id)
            .ToListAsync(ct);

        return shopIds.ToHashSet();
    }

    public async Task<HashSet<Guid>> GetShopIdsByCityIdsAsync(IReadOnlyCollection<Guid> cityIds, CancellationToken ct = default)
    {
        if (cityIds.Count == 0)
            return [];

        var shopIds = await _repository
            .AsNoTracking()
            .Where(s => cityIds.Contains(s.Location.CityId))
            .Select(s => s.Id)
            .ToListAsync(ct);

        return shopIds.ToHashSet();
    }

    public Task<List<CoffeeShop>> ListForEnrichmentAsync(
        IReadOnlyCollection<Guid> shopIds,
        decimal minLat, decimal maxLat, decimal minLon, decimal maxLon,
        CancellationToken ct = default) =>
        _repository
            .AsSingleQuery()
            .Where(s => shopIds.Contains(s.Id)
                        || (s.Location.Latitude >= minLat && s.Location.Latitude <= maxLat
                            && s.Location.Longitude >= minLon && s.Location.Longitude <= maxLon))
            .ToListAsync(ct);
}
