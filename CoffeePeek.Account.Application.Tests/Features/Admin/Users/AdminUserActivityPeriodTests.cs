using System;
using Xunit;
using CoffeePeek.Account.Application.Features.Admin.Users;
using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Account.Application.Tests.Features.Admin.Users;

public sealed class AdminUserActivityPeriodTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-08T10:00:00Z");

    [Theory]
    [InlineData("week", "2026-12-06T21:00:00Z", "2026-12-13T21:00:00Z")]
    [InlineData("month", "2026-11-30T21:00:00Z", "2026-12-31T21:00:00Z")]
    public void CalendarPeriodsUseMinskMidnightAndMonday(string kind, string from, string to)
    {
        var period = AdminUserActivityPeriod.Create(kind, null, Now);
        Assert.Equal(DateTimeOffset.Parse(from).UtcDateTime, period.StartsAtUtc);
        Assert.Equal(DateTimeOffset.Parse(to).UtcDateTime, period.EndsAtUtc);
        Assert.Equal(Now.UtcDateTime, period.EffectiveEndUtc);
    }

    [Fact]
    public void AllTimeHasNoLowerBoundAndHistoryUsesSelectedPeriodEnd()
    {
        var all = AdminUserActivityPeriod.Create("all", null, Now);
        Assert.Null(all.StartsAtUtc); Assert.Null(all.EndsAtUtc);
        Assert.Equal(Now.UtcDateTime, all.EffectiveEndUtc);
        var historic = AdminUserActivityPeriod.Create("month", new(2026, 10, 4), Now);
        Assert.Equal(DateTimeOffset.Parse("2026-10-31T21:00:00Z").UtcDateTime, historic.EffectiveEndUtc);
    }

    [Fact]
    public void FuturePeriodIsEmptyRatherThanInvalidUpstreamRange()
    {
        var future = AdminUserActivityPeriod.Create("week", new(2027, 1, 4), Now);
        Assert.Equal(Now.UtcDateTime, future.EffectiveStartUtc);
        Assert.Equal(future.EffectiveStartUtc, future.EffectiveEndUtc);
    }

    [Theory]
    [InlineData("invalid", 2026)]
    [InlineData("week", 1999)]
    public void InvalidPeriodsRejectBeforeAnySourceQuery(string kind, int year) =>
        Assert.Throws<ValidationException>(() => AdminUserActivityPeriod.Create(kind, new(year, 1, 1), Now));
}
