using System.Net;
using System.Net.Http.Json;
using CoffeePeek.Account.Infrastructure.Notifications;
using CoffeePeek.Contract.Dtos.PublicAddresses;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Kernel.Exceptions;
using Moq;

namespace CoffeePeek.Account.Infrastructure.Tests.Notifications;

public sealed class NotificationCityLookupTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CitySlugUsesTheExistingTrustedShopsTransport()
    {
        var cityId = Guid.NewGuid();
        using var handler = new Handler((request, _) =>
        {
            Assert.Equal("/internal/public-addresses/cities/by-slug/minsk", request.RequestUri!.AbsolutePath);
            Assert.True(request.Headers.Contains(GatewayHeaderConsts.XGatewayAuth));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new PublicAddressMetadata(cityId, "minsk", "/cities/minsk", 1))
            });
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://shops.test") };
        Assert.Equal(cityId, await Lookup(http).ResolveAsync("minsk", Ct));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task MissingAndUnavailableCitiesStayDistinct(HttpStatusCode status)
    {
        using var handler = new Handler((_, _) => Task.FromResult(new HttpResponseMessage(status)));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://shops.test") };
        if (status == HttpStatusCode.NotFound) Assert.Null(await Lookup(http).ResolveAsync("missing", Ct));
        else await Assert.ThrowsAsync<ServiceUnavailableException>(() => Lookup(http).ResolveAsync("minsk", Ct));
    }

    [Fact]
    public async Task CallerCancellationRemainsCancellation()
    {
        using var handler = new Handler((_, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://shops.test") };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Lookup(http).ResolveAsync("minsk", new CancellationToken(true)));
    }

    private static NotificationCityLookup Lookup(HttpClient http)
    {
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(x => x.CreateClient("notification-target-shops")).Returns(http);
        return new NotificationCityLookup(new PublicAddressHttpClient(factory.Object,
            Microsoft.Extensions.Options.Options.Create(new GatewayAuthOptions { SecretKey = "notification-city-lookup-test-only-key" })));
    }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
