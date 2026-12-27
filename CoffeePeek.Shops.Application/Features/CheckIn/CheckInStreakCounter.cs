using CoffeePeek.Contract.Dtos.CheckIns;
using CoffeePeek.Shared.Kernel.Time;

namespace CoffeePeek.Shops.Application.Features.CheckIn;

/// <summary>Consumes distinct or repeated creation timestamps newest first. Only the current uninterrupted run is needed.</summary>
public sealed class CheckInStreakCounter(DateOnly today, TimeZoneInfo zone)
{
    private DateOnly expected = today;
    private int days;
    private bool checkedInToday;

    public bool Add(DateTimeOffset created)
    {
        var day = CalendarClock.Date(created, zone);
        if (day > today) return true;
        if (days == 0 && day == today.AddDays(-1)) expected = day;
        if (day < expected) return false;
        if (day > expected) return true;
        days++;
        checkedInToday |= day == today;
        expected = expected.AddDays(-1);
        return true;
    }

    /// <summary>Everything since <paramref name="day"/> was read and the streak is unbroken, so earlier days matter.</summary>
    public bool ReachesBefore(DateOnly day) => expected < day;

    public CheckInStreakDto Snapshot() => new(days, checkedInToday, today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        CalendarClock.At(today.AddDays(1), TimeOnly.MinValue, zone).ToUnixTimeSeconds());
}
