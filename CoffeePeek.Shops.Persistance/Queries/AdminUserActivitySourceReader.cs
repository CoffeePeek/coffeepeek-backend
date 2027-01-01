using CoffeePeek.Contract.Dtos.Admin;
using CoffeePeek.Shops.Application.Features.Admin.Stats;
using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Queries;

public sealed class AdminUserActivitySourceReader(ShopsDbContext db) : IAdminUserActivitySourceReader
{
    public Task<AdminUserActivitySourceDto> ReadAsync(DateTime? fromUtc, DateTime toUtc, CancellationToken ct)
    {
        // Admin creation activity includes private homes and pending/rejected visits. Publication and GPS are unrelated.
        var visits = db.CheckIns.AsNoTracking().Where(c => c.DeletedAtUtc == null && c.CreatedAtUtc < toUtc);
        if (fromUtc.HasValue) visits = visits.Where(c => c.CreatedAtUtc >= fromUtc.Value);
        return ReadAsync(visits, db.Shops.AsNoTracking(), fromUtc, toUtc, ct);
    }

    public Task<AdminUserActivitySourceDto> ReadPublicAsync(DateTime? fromUtc, DateTime toUtc, CancellationToken ct)
    {
        var visits = CheckInEligibility.Public(db).AsNoTracking().Where(c => c.VisitedAt < toUtc);
        if (fromUtc.HasValue) visits = visits.Where(c => c.VisitedAt >= fromUtc.Value);
        return ReadAsync(visits, db.Shops.AsNoTracking().Where(s => !s.IsHidden), fromUtc, toUtc, ct);
    }

    private async Task<AdminUserActivitySourceDto> ReadAsync(IQueryable<CheckIn> visits, IQueryable<CoffeeShop> shops,
        DateTime? fromUtc, DateTime toUtc, CancellationToken ct)
    {
        var counts = await visits.GroupBy(c => c.UserId).Select(g => new AdminUserActivityCountsDto(g.Key,
            g.Count(c => c.Kind == CheckInKind.Home), g.Count(c => c.Kind == CheckInKind.Shop), 0, 0, 0)).ToArrayAsync(ct);
        shops = shops.Where(s => s.CreatorId != null && s.CreatedAtUtc < toUtc);
        if (fromUtc.HasValue) shops = shops.Where(s => s.CreatedAtUtc >= fromUtc.Value);
        var added = await shops.GroupBy(s => s.CreatorId!.Value).Select(g => new { UserId = g.Key, Count = g.Count() }).ToArrayAsync(ct);
        var rows = counts.ToDictionary(x => x.UserId);
        foreach (var value in added)
        {
            var existing = rows.GetValueOrDefault(value.UserId) ?? new(value.UserId);
            rows[value.UserId] = existing with { AddedShops = value.Count };
        }
        var applied = db.AppliedShopChangeRequests.AsNoTracking().Where(c => c.AppliedAtUtc < toUtc);
        if (fromUtc.HasValue) applied = applied.Where(c => c.AppliedAtUtc >= fromUtc.Value);
        var roasters = db.Roasters.AsNoTracking().Where(r => r.CreatedAtUtc < toUtc);
        if (fromUtc.HasValue) roasters = roasters.Where(r => r.CreatedAtUtc >= fromUtc.Value);
        return new(rows.Values.ToArray(), await applied.Select(c => c.Id).ToArrayAsync(ct),
            await roasters.Select(r => r.Id).ToArrayAsync(ct));
    }
}
