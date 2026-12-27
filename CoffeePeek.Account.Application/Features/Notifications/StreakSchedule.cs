using CoffeePeek.Contract.Dtos.CheckIns;
using CoffeePeek.Shared.Kernel.Time;

namespace CoffeePeek.Account.Application.Features.Notifications;

public static class StreakSchedule
{
    private static readonly TimeOnly Morning = new(9, 0);
    private static readonly TimeOnly Evening = new(20, 0);
    private static readonly TimeOnly Hour = new(23, 0);
    private static readonly TimeOnly Minutes = new(23, 55);

    public static StreakDecision Decide(StreakDueDevice device, CheckInStreakDto state, DateTimeOffset now)
    {
        var zone = CalendarClock.Zone(device.TimeZone);
        var date = CalendarClock.Date(now, zone);
        var day = date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var tomorrow = CalendarClock.At(date.AddDays(1), Morning, zone);
        var priorActive = device.LastStage is >= StreakStage.Morning and <= StreakStage.LastMinutes;
        if (state.LocalDate != day) return new(StreakStage.None, now.AddMinutes(1), device.LastDay ?? day, device.LastStage, device.StartedActivityDay);
        if (state.CheckedInToday || state.Days <= 0)
            return new(priorActive || device.ActivityToken != null ? StreakStage.Cancel : StreakStage.None, tomorrow, day, StreakStage.Cancel, null);
        if (priorActive && device.LastDay != day)
            return new(StreakStage.Cancel, now.AddSeconds(5), day, StreakStage.None, null);
        var local = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var (stage, next) = StageAt(local, date, zone);
        // Today was already closed by a check-in that has since been deleted: plan the next stage, but do not notify right after the deletion.
        var reopened = device.LastDay == day && device.LastStage == StreakStage.Cancel;
        var alreadySent = reopened || device.LastDay == day && device.LastStage >= stage;
        return new(alreadySent ? StreakStage.None : stage, next, day, stage, device.StartedActivityDay == day ? day : null);
    }

    private static (StreakStage, DateTimeOffset) StageAt(TimeOnly local, DateOnly date, TimeZoneInfo zone) =>
        local < Morning ? (StreakStage.None, CalendarClock.At(date, Morning, zone))
        : local < Evening ? (StreakStage.Morning, CalendarClock.At(date, Evening, zone))
        : local < Hour ? (StreakStage.Evening, CalendarClock.At(date, Hour, zone))
        : local < Minutes ? (StreakStage.LastHour, CalendarClock.At(date, Minutes, zone))
        : (StreakStage.LastMinutes, CalendarClock.At(date.AddDays(1), TimeOnly.MinValue, zone));
}
