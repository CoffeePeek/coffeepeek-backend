using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Account.Domain.Entities.Notifications;
using CoffeePeek.Account.Persistence.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Persistence.Notifications;

public sealed class StreakDispatchStore(AccountDbContext db, TimeProvider time) : IStreakDispatchStore
{
    private IQueryable<PushDevice> Eligible() => db.PushDevices.Where(d => d.StreakPlatform != null
        && db.NotificationPreferences.Any(p => p.UserId == d.UserId && p.PushEnabled)
        && db.Users.Any(u => u.Id == d.UserId && !u.IsSoftDelete && !u.IsBlocked));

    public async Task<StreakDueDevice?> ClaimAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var id = await Eligible().Where(d => d.StreakNextAtUtc <= now)
            .OrderBy(d => d.StreakNextAtUtc).Select(d => (Guid?)d.Id).FirstOrDefaultAsync(ct);
        if (id is null) return null;
        var claimId = Guid.NewGuid();
        var count = await Eligible().Where(d => d.Id == id && d.StreakNextAtUtc <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.StreakClaimId, claimId)
                .SetProperty(d => d.StreakNextAtUtc, now.AddMinutes(2)), ct);
        if (count != 1) return null;
        return await Eligible().AsNoTracking().Where(d => d.Id == id && d.StreakClaimId == claimId)
            .Select(d => new StreakDueDevice(d.Id, d.UserId, d.Revision, d.StreakClaimId, d.Token,
                d.StreakPlatform!, d.StreakTimeZone!, d.StreakLanguage!, d.StreakStartToken, d.StreakActivityToken,
                d.StreakActivityDate, d.StreakLastDay, (StreakStage)d.StreakLastStage, d.StreakStartedActivityDay))
            .SingleOrDefaultAsync(ct);
    }

    public Task<bool> IsCurrentAsync(StreakDueDevice device, CancellationToken ct) => Owned(device).AnyAsync(ct);

    public async Task CompleteAsync(StreakDueDevice device, StreakDecision decision, CancellationToken ct) =>
        await Owned(device).ExecuteUpdateAsync(s => s.SetProperty(d => d.StreakNextAtUtc, decision.NextAt.UtcDateTime)
            .SetProperty(d => d.StreakLastDay, decision.Day).SetProperty(d => d.StreakLastStage, (int)decision.PersistStage)
            .SetProperty(d => d.StreakStartedActivityDay, decision.StartedActivityDay)
            .SetProperty(d => d.StreakActivityToken, d => decision.Send == StreakStage.Cancel ? null : d.StreakActivityToken)
            .SetProperty(d => d.StreakActivityDate, d => decision.Send == StreakStage.Cancel ? null : d.StreakActivityDate), ct);

    /// <summary>Forgetting an ended activity leaves the next attempt with nothing but the notification to clear.</summary>
    public async Task RetryAsync(StreakDueDevice device, TimeSpan delay, bool activityEnded, CancellationToken ct) =>
        await Owned(device).ExecuteUpdateAsync(s => s.SetProperty(d => d.StreakNextAtUtc, time.GetUtcNow().UtcDateTime.Add(delay))
            .SetProperty(d => d.StreakActivityToken, d => activityEnded ? null : d.StreakActivityToken)
            .SetProperty(d => d.StreakActivityDate, d => activityEnded ? null : d.StreakActivityDate), ct);

    private IQueryable<PushDevice> Owned(StreakDueDevice d) => Eligible().Where(x => x.Id == d.Id && x.UserId == d.UserId
        && x.Revision == d.DeviceRevision && x.StreakClaimId == d.ClaimId);
}
