using CoffeePeek.Account.Application.Features.Analytics;
using CoffeePeek.AccountService.Controllers;
using CoffeePeek.AccountService.Controllers.Contracts;
using CoffeePeek.Shared.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace CoffeePeek.Account.Infrastructure.Tests;

public sealed class AnalyticsPreferenceControllerTests
{
    [Fact]
    public async Task ARequestFromThePreviousAccountCannotChangeTheCurrentAccount()
    {
        var store = new Mock<IAnalyticsPreferenceStore>(MockBehavior.Strict);
        var viewer = new Mock<IUserContext>();
        viewer.Setup(v => v.GetUserId()).Returns(Guid.NewGuid());
        var controller = new AnalyticsPreferenceController(store.Object, viewer.Object);
        var response = await controller.Set(new(Guid.NewGuid(), true), TestContext.Current.CancellationToken);
        Assert.IsType<ConflictResult>(response);
        store.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ReadsUseAuthenticatedIdentityAndResponsesAreNotCacheable()
    {
        var account = Guid.NewGuid();
        var store = new Mock<IAnalyticsPreferenceStore>();
        store.Setup(s => s.GetAsync(account, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AnalyticsPreference(account, false, DateTime.UtcNow));
        var viewer = new Mock<IUserContext>();
        viewer.Setup(v => v.GetUserId()).Returns(account);
        var controller = new AnalyticsPreferenceController(store.Object, viewer.Object);
        Assert.IsType<OkObjectResult>(await controller.Get(TestContext.Current.CancellationToken));
        Assert.NotEmpty(typeof(AnalyticsPreferenceController).GetCustomAttributes(typeof(AuthorizeAttribute), true));
        var cache = Assert.Single(typeof(AnalyticsPreferenceController)
            .GetCustomAttributes(typeof(ResponseCacheAttribute), true).Cast<ResponseCacheAttribute>());
        Assert.True(cache.NoStore);
    }
}
