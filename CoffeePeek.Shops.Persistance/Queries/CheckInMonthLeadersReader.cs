using CoffeePeek.Contract.Dtos.CheckIns;
using CoffeePeek.Shops.Application.Features.Profiles;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Queries;

/// <summary>Same check-ins, visit time and UTC days as the profile activity calendar, for the current month.</summary>
public sealed class CheckInMonthLeadersReader(ShopsDbContext db, TimeProvider time) : ICheckInMonthLeadersReader
{
    public async Task<CheckInMonthLeadersDto> ReadAsync(Guid userId, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var month = ProfileActivityMonth.Parse(now.Year, now.Month);
        var visits = CheckInEligibility.Public(db).AsNoTracking()
            .Where(c => c.VisitedAt >= month.UtcFrom && c.VisitedAt < month.UtcTo);
        var days = await visits.Where(c => c.UserId == userId).Select(c => c.VisitedAt.Date).Distinct().CountAsync(ct);
        if (days == 0) return new(0, []);
        // shortcut: counts the whole month on every profile view; add a VisitedAt index or a cache when this query gets slow.
        var ahead = await visits.GroupBy(c => c.UserId)
            .Where(g => g.Select(c => c.VisitedAt.Date).Distinct().Count() > days)
            .Select(g => g.Key).ToArrayAsync(ct);
        return new(days, ahead);
    }
}
