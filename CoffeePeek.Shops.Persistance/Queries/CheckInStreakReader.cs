using CoffeePeek.Contract.Dtos.CheckIns;
using CoffeePeek.Shared.Kernel.Time;
using CoffeePeek.Shops.Application.Features.CheckIn;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Queries;

public sealed class CheckInStreakReader(ShopsDbContext db, TimeProvider time) : ICheckInStreakReader
{
    public async Task<CheckInStreakDto> ReadAsync(Guid userId, string timeZone, CancellationToken ct) =>
        (await ReadManyAsync([userId], CalendarClock.Zone(timeZone), ct))[userId];

    public async Task<IReadOnlyDictionary<Guid, CheckInStreakDto>> ReadManyAsync(IReadOnlyCollection<Guid> userIds,
        TimeZoneInfo zone, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var today = CalendarClock.Date(now, zone);
        var counters = userIds.Distinct().ToDictionary(id => id, _ => new CheckInStreakCounter(today, zone));
        var ids = counters.Keys.ToArray();
        // Both home and shop check-ins share this table. Backdated visit dates do not backfill a daily habit.
        // ponytail: streams every timestamp of the requested authors; group by local day in SQL if pages get heavy.
        var rows = db.CheckIns.AsNoTracking()
            .Where(x => ids.Contains(x.UserId) && x.DeletedAtUtc == null && x.CreatedAtUtc <= now.UtcDateTime)
            .OrderBy(x => x.UserId).ThenByDescending(x => x.CreatedAtUtc).Select(x => new { x.UserId, x.CreatedAtUtc });
        var finished = new HashSet<Guid>();
        await foreach (var row in rows.AsAsyncEnumerable().WithCancellation(ct))
            if (!finished.Contains(row.UserId)
                && !counters[row.UserId].Add(new DateTimeOffset(DateTime.SpecifyKind(row.CreatedAtUtc, DateTimeKind.Utc))))
                finished.Add(row.UserId);
        return counters.ToDictionary(x => x.Key, x => x.Value.Snapshot());
    }
}
