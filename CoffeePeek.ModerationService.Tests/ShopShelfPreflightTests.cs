using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Moderation.Infrastructure.Shops;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.Extensions.Options;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace CoffeePeek.ModerationService.Tests;

public sealed class ShopShelfPreflightTests
{
    [Fact]
    public async Task ResilienceRejectionsReturnUnavailableButCallerCancellationPropagates()
    {
        var change = new ShopCoffeeShelfChange(new string('f', 64), [new("guji", 250, true)]);
        var options = Options.Create(new GatewayAuthOptions { SecretKey = "local-shelf-resilience-test-only" });
        var ct = TestContext.Current.CancellationToken;
        foreach (var error in new Exception[] { new BrokenCircuitException(), new TimeoutRejectedException() })
        {
            using var client = new HttpClient(new Failure(error)) { BaseAddress = new Uri("http://shops.test") };
            var preflight = new ShopShelfPreflight(new Factory(client), options);
            Assert.Equal(503, await preflight.ValidateAsync(Guid.NewGuid(), "corner", change, ct));
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.Cancel();
        using var canceled = new HttpClient(new Failure(new OperationCanceledException(cts.Token)))
            { BaseAddress = new Uri("http://shops.test") };
        var service = new ShopShelfPreflight(new Factory(canceled), options);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.ValidateAsync(Guid.NewGuid(), "corner", change, cts.Token));
    }

    private sealed class Factory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class Failure(Exception error) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromException<HttpResponseMessage>(error);
    }
}
