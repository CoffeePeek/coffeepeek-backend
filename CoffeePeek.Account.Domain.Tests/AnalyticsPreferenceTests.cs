using CoffeePeek.Account.Domain.Entities.RoleAggregate;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using Xunit;

namespace CoffeePeek.Account.Domain.Tests;

public sealed class AnalyticsPreferenceTests
{
    [Fact]
    public void NewAccountsHaveEnabledDefaultWithoutAnExplicitDecision()
    {
        var password = User.Register("test@example.com", "tester", "hash", Role.Create("User"));
        var external = User.CreateExternal("other@example.com", "google", "provider-id");
        Assert.True(password.AnalyticsEnabled);
        Assert.True(external.AnalyticsEnabled);
        Assert.Null(password.AnalyticsPreferenceUpdatedAtUtc);
        Assert.Null(external.AnalyticsPreferenceUpdatedAtUtc);
    }

    [Fact]
    public void ExplicitChoiceCanDisableAndEnableAnalytics()
    {
        var user = User.CreateExternal("test@example.com", "apple", "provider-id");
        var at = new DateTime(2026, 11, 13, 12, 0, 0, DateTimeKind.Utc);
        user.SetAnalyticsEnabled(false, at);
        Assert.False(user.AnalyticsEnabled);
        Assert.Equal(at, user.AnalyticsPreferenceUpdatedAtUtc);
        user.SetAnalyticsEnabled(true, at.AddMinutes(1));
        Assert.True(user.AnalyticsEnabled);
        Assert.Equal(at.AddMinutes(1), user.AnalyticsPreferenceUpdatedAtUtc);
    }
}
