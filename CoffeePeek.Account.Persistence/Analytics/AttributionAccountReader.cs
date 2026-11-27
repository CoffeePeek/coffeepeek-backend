using CoffeePeek.Account.Application.Features.Analytics;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Contract.Dtos.Attribution;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Account.Persistence.Analytics;

public sealed class AttributionAccountReader(AccountDbContext db) : IAttributionAccountReader
{
    public async Task<AttributionAccountDto?> GetAsync(Guid userId, CancellationToken ct)
    {
        var row = await db.Users.AsNoTracking().Where(u => u.Id == userId && !u.IsBlocked && !u.IsSoftDelete)
            .Select(u => new { u.Id, u.CreatedAtUtc, u.AnalyticsEnabled, u.AnalyticsPreferenceUpdatedAtUtc }).SingleOrDefaultAsync(ct);
        return row is null ? null : new(row.Id, new DateTimeOffset(DateTime.SpecifyKind(row.CreatedAtUtc, DateTimeKind.Utc)), row.AnalyticsEnabled,
            row.AnalyticsPreferenceUpdatedAtUtc?.ToUniversalTime().ToString("O") ?? "default");
    }
}
