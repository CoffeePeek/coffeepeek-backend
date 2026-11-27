using System.Net;
using System.Text.Json;
using CoffeePeek.Moderation.Infrastructure.Shops;

namespace CoffeePeek.ModerationService.Tests;

public sealed class ShopsActiveMenuDrinkCatalogTests
{
    [Fact]
    public async Task ReadsCurrentPublicCatalogOnEveryCallIncludingDynamicDrinks()
    {
        using var handler = new CatalogHandler((call, _) => Task.FromResult(Json(call == 1
            ? "{\"isSuccess\":true,\"data\":{\"drinks\":[{\"slug\":\"siphon\",\"category\":\"Filter\"}]}}"
            : "{\"isSuccess\":true,\"data\":{\"drinks\":[{\"slug\":\"espresso\"}]}}")));
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://shops.test") };
        var catalog = new ShopsActiveMenuDrinkCatalog(new ClientFactory(client));
        Assert.Equal(["siphon"], await catalog.GetActiveSlugsAsync(TestContext.Current.CancellationToken));
        Assert.Equal(["espresso"], await catalog.GetActiveSlugsAsync(TestContext.Current.CancellationToken));
        Assert.Equal(2, handler.Calls);
    }

    [Theory]
    [InlineData("{\"isSuccess\":false,\"data\":{\"drinks\":[{\"slug\":\"siphon\"}]}}")]
    [InlineData("null")]
    [InlineData("{\"isSuccess\":true,\"data\":{\"drinks\":[null]}}")]
    [InlineData("{\"isSuccess\":true,\"data\":null}")]
    [InlineData("{\"isSuccess\":true,\"data\":{\"drinks\":null}}")]
    [InlineData("{\"isSuccess\":true,\"data\":{\"drinks\":[{\"slug\":\" \"}]}}")]
    public async Task RejectedOrIncompleteEnvelope_FailsClosed(string body)
    {
        using var handler = new CatalogHandler((_, _) => Task.FromResult(Json(body)));
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://shops.test") };
        var catalog = new ShopsActiveMenuDrinkCatalog(new ClientFactory(client));
        await Assert.ThrowsAsync<HttpRequestException>(() => catalog.GetActiveSlugsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task HttpFailure_FailsClosed()
    {
        using var handler = new CatalogHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://shops.test") };
        var catalog = new ShopsActiveMenuDrinkCatalog(new ClientFactory(client));
        await Assert.ThrowsAsync<HttpRequestException>(() => catalog.GetActiveSlugsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task MalformedCatalog_FailsClosed()
    {
        using var handler = new CatalogHandler((_, _) => Task.FromResult(Json("invalid")));
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://shops.test") };
        var catalog = new ShopsActiveMenuDrinkCatalog(new ClientFactory(client));
        await Assert.ThrowsAsync<JsonException>(() => catalog.GetActiveSlugsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CallerCancellation_IsForwardedAndPropagated()
    {
        using var cancellation = new CancellationTokenSource();
        using var handler = new CatalogHandler((_, token) => {
            cancellation.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.FromResult(Json("{}"));
        });
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://shops.test") };
        var catalog = new ShopsActiveMenuDrinkCatalog(new ClientFactory(client));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => catalog.GetActiveSlugsAsync(cancellation.Token));
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) {
        Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

    private sealed class ClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            Assert.Equal("shops-roaster-lookup", name);
            return client;
        }
    }

    private sealed class CatalogHandler(Func<int, CancellationToken, Task<HttpResponseMessage>> response) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("/api/menu/drinks", request.RequestUri!.PathAndQuery);
            return response(++Calls, ct);
        }
    }
}
