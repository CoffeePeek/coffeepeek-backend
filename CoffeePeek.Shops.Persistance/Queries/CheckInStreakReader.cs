using CoffeePeek.Contract.Dtos.CheckIns;
using CoffeePeek.Shared.Kernel.Time;
using CoffeePeek.Shops.Application.Features.CheckIn;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Queries;

public sealed class CheckInStreakReader(ShopsDbContext db, TimeProvider time) : ICheckInStreakReader
{
    public async Task<CheckInStreakDto> ReadAsync(Guid userId, string timeZone, CancellationToken ct)
    {
        var zone = CalendarClock.Zone(timeZone);
        var now = time.GetUtcNow();
        var counter = new CheckInStreakCounter(CalendarClock.Date(now, zone), zone);
        // Both home and shop check-ins share this table. Backdated visit dates do not backfill a daily habit.
        var timestamps = db.CheckIns.AsNoTracking()
            .Where(x => x.UserId == userId && x.DeletedAtUtc == null && x.CreatedAtUtc <= now.UtcDateTime)
            .OrderByDescending(x => x.CreatedAtUtc).Select(x => x.CreatedAtUtc);
        await foreach (var created in timestamps.AsAsyncEnumerable().WithCancellation(ct))
            if (!counter.Add(new DateTimeOffset(DateTime.SpecifyKind(created, DateTimeKind.Utc)))) break;
        return counter.Snapshot();
    }
}
