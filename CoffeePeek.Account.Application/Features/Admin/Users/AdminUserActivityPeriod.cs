using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Account.Application.Features.Admin.Users;

public sealed record AdminUserActivityPeriod(string Period, DateTime? StartsAtUtc, DateTime? EndsAtUtc,
    DateTime AsOfUtc, string TimeZone = "Europe/Minsk")
{
    [System.Text.Json.Serialization.JsonIgnore]
    public DateTime? EffectiveStartUtc => StartsAtUtc is { } start && start > EffectiveEndUtc ? EffectiveEndUtc : StartsAtUtc;

    [System.Text.Json.Serialization.JsonIgnore]
    public DateTime EffectiveEndUtc => EndsAtUtc is { } end && end < AsOfUtc ? end : AsOfUtc;

    public static AdminUserActivityPeriod Create(string period, DateOnly? date, DateTimeOffset now)
    {
        if (period is not ("all" or "week" or "month"))
            throw new ValidationException("Period must be all, week or month.");
        if (date is { Year: < 2000 or > 2100 })
            throw new ValidationException("Date must be between 2000 and 2100.");
        if (period == "all") return new(period, null, null, now.UtcDateTime);
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Minsk");
        var day = date ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var start = period == "week" ? day.AddDays(-(((int)day.DayOfWeek + 6) % 7)) : new DateOnly(day.Year, day.Month, 1);
        var end = period == "week" ? start.AddDays(7) : start.AddMonths(1);
        return new(period,
            TimeZoneInfo.ConvertTimeToUtc(start.ToDateTime(TimeOnly.MinValue), zone),
            TimeZoneInfo.ConvertTimeToUtc(end.ToDateTime(TimeOnly.MinValue), zone), now.UtcDateTime);
    }
}
