using CoffeePeek.Account.Application.Features.Analytics;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Persistence.Analytics;

public sealed class AnalyticsPreferenceStore(AccountDbContext db) : IAnalyticsPreferenceStore
{
    public async Task<AnalyticsPreference> GetAsync(Guid accountId, CancellationToken ct) =>
        await db.Users.AsNoTracking()
            .Where(u => u.Id == accountId && !u.IsSoftDelete && !u.IsBlocked)
            .Select(u => new AnalyticsPreference(u.Id, u.AnalyticsEnabled, u.AnalyticsPreferenceUpdatedAtUtc))
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("User not found.");

    public async Task<AnalyticsPreference> SetAsync(Guid accountId, bool enabled, bool onlyIfUnset, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(
            u => u.Id == accountId && !u.IsSoftDelete && !u.IsBlocked, ct)
            ?? throw new NotFoundException("User not found.");
        if (onlyIfUnset && user.AnalyticsPreferenceUpdatedAtUtc is not null)
            return new(user.Id, user.AnalyticsEnabled, user.AnalyticsPreferenceUpdatedAtUtc);
        user.SetAnalyticsEnabled(enabled, DateTime.UtcNow);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("Analytics preference changed. Reload and retry.");
        }
        return new(user.Id, user.AnalyticsEnabled, user.AnalyticsPreferenceUpdatedAtUtc);
    }
}
