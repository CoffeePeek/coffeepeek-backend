using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shared.Kernel.Time;

public static class CalendarClock
{
    public static TimeZoneInfo Zone(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 100 || !TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone))
            throw new ValidationException("A valid time zone is required.");
        return zone;
    }

    /// <summary>Lenient variant for public reads: a missing or unknown zone falls back to UTC instead of failing.</summary>
    public static TimeZoneInfo ZoneOrUtc(string? id) =>
        id is { Length: > 0 and <= 100 } && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : TimeZoneInfo.Utc;

    public static DateOnly Date(DateTimeOffset utc, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utc, zone).DateTime);

    public static DateTimeOffset At(DateOnly date, TimeOnly time, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}
