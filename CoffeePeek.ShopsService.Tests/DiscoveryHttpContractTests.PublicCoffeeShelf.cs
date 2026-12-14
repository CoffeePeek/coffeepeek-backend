using System.Net;
using System.Text.Json;
using CoffeePeek.Contract.Dtos.Discovery;
using Moq;

namespace CoffeePeek.ShopsService.Tests;

public sealed partial class DiscoveryHttpContractTests
{
    [Fact]
    public async Task PublicShopCoffeeShelfIsAnonymousReadOnlyAndNeverReturnsPrivateFields()
    {
        var ct = TestContext.Current.CancellationToken;
        const string url = "/api/CoffeeShops/corner/coffee-shelf";
        queries.Setup(q => q.ShopCoffeeShelfAsync("corner", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PublicShopCoffeeShelf(new string('f', 64), [new("guji", "Guji", "Roast", 250)]));
        using var response = await client.GetAsync(url, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Assert.True(json.RootElement.GetProperty("isSuccess").GetBoolean());
        var data = json.RootElement.GetProperty("data");
        Assert.Equal(["items", "shelfVersion"], data.EnumerateObject().Select(x => x.Name).Order().ToArray());
        var pack = Assert.Single(data.GetProperty("items").EnumerateArray());
        Assert.Equal(["coffeeName", "coffeeSlug", "roasterName", "weightGrams"],
            pack.EnumerateObject().Select(x => x.Name).Order().ToArray());
        Assert.Equal(250, pack.GetProperty("weightGrams").GetInt32());
        using var write = await client.PutAsync(url, Content("""{"items":[]}"""), ct);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, write.StatusCode);
        bus.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task PublicShopCoffeeShelfReturnsUncachedNotFoundForUnavailableShop()
    {
        using var response = await client.GetAsync("/api/CoffeeShops/hidden/coffee-shelf", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
    }
}
