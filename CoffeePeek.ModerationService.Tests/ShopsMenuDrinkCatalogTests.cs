using System.Net;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Moderation.Infrastructure.Shops;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Kernel.Exceptions;
using Microsoft.Extensions.Options;

namespace CoffeePeek.ModerationService.Tests;

public sealed class ShopsMenuDrinkCatalogTests
{
    [Fact]
    public async Task ReadsCurrentCatalogAndAuthenticatesServiceRequest()
    {
        var handler = new Reply(HttpStatusCode.OK,
            """{"isSuccess":true,"data":{"drinks":[{"slug":"siphon","nameRu":"Сифон","nameEn":"Siphon","category":"Filter","sortOrder":150}]}}""");

        var drinks = await Catalog(handler).GetActiveAsync(TestContext.Current.CancellationToken);

        Assert.Equal("siphon", Assert.Single(drinks).Slug);
        Assert.Equal(CoffeeDrinkCategory.Filter, drinks[0].Category);
        Assert.Equal("/api/menu/drinks", handler.Path);
        Assert.Equal("gateway-test", handler.GatewayAuth);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "unavailable")]
    [InlineData(HttpStatusCode.OK, "{\"isSuccess\":false}")]
    [InlineData(HttpStatusCode.OK, "{\"isSuccess\":true,\"data\":{}}")]
    [InlineData(HttpStatusCode.OK, "not json")]
    public async Task UnavailableOrMalformedCatalog_Is503InsteadOfRejectingValidDrinks(HttpStatusCode status, string body)
    {
        var error = await Assert.ThrowsAsync<ServiceUnavailableException>(() =>
            Catalog(new Reply(status, body)).GetActiveAsync(TestContext.Current.CancellationToken));
        Assert.Equal(503, error.StatusCode);
    }

    private static ShopsMenuDrinkCatalog Catalog(HttpMessageHandler handler) =>
        new(new ClientFactory(handler), Options.Create(new GatewayAuthOptions { SecretKey = "gateway-test" }));

    private sealed class ClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            Assert.Equal("shops-menu-catalog", name);
            return new(handler, disposeHandler: false) { BaseAddress = new("http://shops/") };
        }
    }

    private sealed class Reply(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public string? Path { get; private set; }
        public string? GatewayAuth { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Path = request.RequestUri!.AbsolutePath;
            GatewayAuth = request.Headers.GetValues("X-Gateway-Auth").Single();
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
}
