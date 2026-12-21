using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Contract.Dtos.CheckIns;
using CoffeePeek.Shared.Kernel.Time;

namespace CoffeePeek.Account.Infrastructure.Tests.Notifications;

public sealed class StreakScheduleTests
{
    [Theory]
    [InlineData(8, 59, StreakStage.None)]
    [InlineData(9, 0, StreakStage.Morning)]
    [InlineData(20, 0, StreakStage.Evening)]
    [InlineData(23, 0, StreakStage.LastHour)]
    [InlineData(23, 55, StreakStage.LastMinutes)]
    public void DeliversOnlyCurrentPhase(int hour, int minute, StreakStage stage)
    {
        var now = new DateTimeOffset(2026, 12, 21, hour, minute, 0, TimeSpan.Zero);
        var state = new CheckInStreakDto(3, false, "2026-12-21", new DateTimeOffset(now.Date.AddDays(1), TimeSpan.Zero).ToUnixTimeSeconds());
        var decision = StreakSchedule.Decide(Device(), state, now);
        Assert.Equal(stage, decision.Send);
        Assert.True(decision.NextAt > now);
        Assert.Equal(StreakStage.None, StreakSchedule.Decide(Device() with { LastDay = state.LocalDate, LastStage = stage }, state, now).Send);
    }

    [Fact]
    public void SuccessfulCheckInCancelsExistingCardAndSchedulesTomorrow()
    {
        var now = new DateTimeOffset(2026, 12, 21, 20, 1, 0, TimeSpan.Zero);
        var state = new CheckInStreakDto(4, true, "2026-12-21", now.AddHours(4).ToUnixTimeSeconds());
        var result = StreakSchedule.Decide(Device() with { LastDay = state.LocalDate, LastStage = StreakStage.Evening }, state, now);
        Assert.Equal(StreakStage.Cancel, result.Send);
        Assert.Equal(new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero), result.NextAt);
    }

    [Fact]
    public void DayBoundariesFollowDstRatherThanAdding24Hours()
    {
        var day = new DateOnly(2026, 3, 29);
        var zone = CalendarClock.Zone("Europe/Berlin");
        Assert.Equal(TimeSpan.FromHours(23), CalendarClock.At(day.AddDays(1), TimeOnly.MinValue, zone)
            - CalendarClock.At(day, TimeOnly.MinValue, zone));
    }

    private static StreakDueDevice Device() => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "fcm",
        "android", "UTC", "ru", null, null, null, null, StreakStage.None, null);
}
