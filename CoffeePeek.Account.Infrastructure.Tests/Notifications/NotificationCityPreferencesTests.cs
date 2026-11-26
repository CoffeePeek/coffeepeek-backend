using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Shared.Kernel.Exceptions;
using Moq;

namespace CoffeePeek.Account.Infrastructure.Tests.Notifications;

public sealed class NotificationCityPreferencesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly Mock<IPushNotificationStore> store = new();
    private readonly Mock<INotificationCityLookup> cities = new();

    [Fact]
    public async Task ResolvesPublicCityBeforeWritingTheAuthenticatedAccount()
    {
        var user = Guid.NewGuid(); var city = Guid.NewGuid();
        cities.Setup(x => x.ResolveAsync("minsk", Ct)).ReturnsAsync(city);
        await new NotificationCityPreferences(store.Object, cities.Object).SetAsync(user, "minsk", Ct);
        store.Verify(x => x.SetCityAsync(user, city, Ct), Times.Once);
        store.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ExplicitNullClearsWithoutAServiceLookup()
    {
        var user = Guid.NewGuid();
        await new NotificationCityPreferences(store.Object, cities.Object).SetAsync(user, null, Ct);
        store.Verify(x => x.SetCityAsync(user, null, Ct), Times.Once);
        cities.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Minsk")]
    [InlineData("minsk/../../users")]
    [InlineData("api")]
    [InlineData("11111111-1111-1111-1111-111111111111")]
    public async Task InvalidPublicSlugCannotChangeStoredCity(string slug)
    {
        await Assert.ThrowsAsync<ValidationException>(() =>
            new NotificationCityPreferences(store.Object, cities.Object).SetAsync(Guid.NewGuid(), slug, Ct));
        store.VerifyNoOtherCalls(); cities.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task MissingCityPreservesTheExistingSelection()
    {
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new NotificationCityPreferences(store.Object, cities.Object).SetAsync(Guid.NewGuid(), "missing", Ct));
        store.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task LookupFailureAndCancellationArePropagatedWithoutAWrite()
    {
        cities.Setup(x => x.ResolveAsync("offline", Ct)).ThrowsAsync(new ServiceUnavailableException("Unavailable"));
        cities.Setup(x => x.ResolveAsync("cancelled", Ct)).ThrowsAsync(new OperationCanceledException(Ct));
        var preferences = new NotificationCityPreferences(store.Object, cities.Object);
        await Assert.ThrowsAsync<ServiceUnavailableException>(() => preferences.SetAsync(Guid.NewGuid(), "offline", Ct));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => preferences.SetAsync(Guid.NewGuid(), "cancelled", Ct));
        store.VerifyNoOtherCalls();
    }
}
