using CoffeePeek.Contract.Dtos.CheckIns;
using CoffeePeek.Shared.Kernel.Time;
using CoffeePeek.Shops.Application.Features.CheckIn;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Queries;

public sealed class CheckInStreakReader(ShopsDbContext db, TimeProvider time) : ICheckInStreakReader
{
    private const int FirstWindowDays = 8;

    public async Task<CheckInStreakDto> ReadAsync(Guid userId, string timeZone, CancellationToken ct) =>
        (await ReadManyAsync([userId], CalendarClock.Zone(timeZone), ct))[userId];

    /// <summary>Goes back in growing windows and only for authors whose streak is still unbroken, so a long history is not read.</summary>
    public async Task<IReadOnlyDictionary<Guid, CheckInStreakDto>> ReadManyAsync(IReadOnlyCollection<Guid> userIds,
        TimeZoneInfo zone, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var today = CalendarClock.Date(now, zone);
        var counters = userIds.Distinct().ToDictionary(id => id, _ => new CheckInStreakCounter(today, zone));
        var pending = counters.Keys.ToArray();
        var end = now.UtcDateTime.AddTicks(1);
        var days = FirstWindowDays;
        for (var from = today.AddDays(1 - days); pending.Length > 0; days *= 4, from = from.AddDays(-days))
        {
            var start = CalendarClock.At(from, TimeOnly.MinValue, zone).UtcDateTime;
            await CountAsync(counters, pending, start, end, ct);
            pending = pending.Where(id => counters[id].ReachesBefore(from)).ToArray();
            end = start;
        }
        return counters.ToDictionary(x => x.Key, x => x.Value.Snapshot());
    }

    private async Task CountAsync(Dictionary<Guid, CheckInStreakCounter> counters, Guid[] ids, DateTime start, DateTime end, CancellationToken ct)
    {
        // Both home and shop check-ins share this table. Backdated visit dates do not backfill a daily habit.
        var rows = db.CheckIns.AsNoTracking()
            .Where(x => ids.Contains(x.UserId) && x.DeletedAtUtc == null && x.CreatedAtUtc >= start && x.CreatedAtUtc < end)
            .OrderBy(x => x.UserId).ThenByDescending(x => x.CreatedAtUtc).Select(x => new { x.UserId, x.CreatedAtUtc });
        await foreach (var row in rows.AsAsyncEnumerable().WithCancellation(ct))
            counters[row.UserId].Add(new DateTimeOffset(DateTime.SpecifyKind(row.CreatedAtUtc, DateTimeKind.Utc)));
    }
}
