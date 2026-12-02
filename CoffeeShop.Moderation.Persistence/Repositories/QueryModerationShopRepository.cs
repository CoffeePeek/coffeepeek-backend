using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Moderation.Domain.Aggregates;
using CoffeePeek.Moderation.Domain.Aggregates.Enums;
using CoffeePeek.Moderation.Domain.Common.Enums;
using CoffeeShop.Moderation.Persistence.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Moderation.Persistence.Repositories;

public partial class QueryModerationShopRepository(ModerationDbContext dbContext) : IQueryModerationShopRepository
{
    private readonly DbSet<ModerationShop> _repository = dbContext.ModerationShops;

    public Task<ModerationShop?> GetById(Guid id, CancellationToken ct = default)
    {
        return BuildReviewQuery().FirstOrDefaultAsync(s => s.Id == id, ct);
    }

    public async Task<(IReadOnlyList<ModerationShop> Items, int TotalCount)> GetPagedForReviewAsync(
        int page,
        int pageSize,
        ModerationStatus? status,
        string? search,
        CoffeeFocus? coffeeFocus,
        Guid? userId = null,
        CancellationToken ct = default,
        ModerationShopListOptions? options = null)
    {
        options ??= new();
        var query = _repository.AsNoTracking();

        if (status.HasValue)
            query = query.Where(s => s.ModerationStatus == status.Value);

        if (userId.HasValue)
            query = query.Where(s => s.UserId == userId.Value);

        if (coffeeFocus.HasValue)
            query = query.Where(s => s.CoffeeFocus == coffeeFocus.Value);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = ImportCandidateTextSearch.ToILikeContainsPattern(search.ToLowerInvariant().Replace('ё', 'е'));
            query = query.Where(s =>
                EF.Functions.ILike(s.Name.ToLower().Replace("ё", "е"), term, "\\") ||
                (s.Location != null && EF.Functions.ILike(s.Location.Address.ToLower().Replace("ё", "е"), term, "\\")));
        }

        query = FilterShops(query, options, DateTime.UtcNow);
        var rows = ProjectRows(query, options);
        if (options.MinCompleteness.HasValue)
            rows = rows.Where(r => r.Completeness >= options.MinCompleteness.Value);
        if (options.RadiusKm.HasValue)
            rows = rows.Where(r => r.Distance.HasValue && r.Distance <= (double)options.RadiusKm.Value * 1000);

        var totalCount = await rows.CountAsync(ct);
        var offset = ((long)page - 1) * pageSize;
        if (offset >= totalCount) return ([], totalCount);
        // Select the globally ordered page before loading the review collections.
        var ids = await OrderRows(rows, options)
            .ThenBy(r => r.Shop.Id)
            .Skip((int)Math.Max(0, offset))
            .Take(pageSize)
            .Select(r => r.Shop.Id)
            .ToArrayAsync(ct);
        var loaded = await BuildReviewQuery().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var items = ids.Where(loaded.ContainsKey).Select(id => loaded[id]).ToArray();

        return (items, totalCount);
    }

    private IQueryable<ModerationShop> BuildReviewQuery() =>
        _repository.AsNoTracking()
            .Include(s => s.Contact)
            .Include(s => s.Location)
            .Include(s => s.ShopPhotos)
            .Include(s => s.Schedules)
            .ThenInclude(sch => sch.Intervals)
            .Include(s => s.ModerationShopEquipments)
            .Include(s => s.ModerationCoffeeBeanShops)
            .Include(s => s.ModerationRoasterShops)
            .Include(s => s.ModerationShopBrewMethods)
            // Six collection includes in one query multiply rows (cartesian explosion); split per collection.
            .AsSplitQuery();
}
