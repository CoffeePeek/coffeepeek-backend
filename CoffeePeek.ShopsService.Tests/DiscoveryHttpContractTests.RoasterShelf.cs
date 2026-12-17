using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoffeePeek.Contract.Dtos.Coffee;
using CoffeePeek.Contract.Dtos.PublicAddresses;
using CoffeePeek.Contract.Dtos.Shop;
using CoffeePeek.Shared.Domain.PublicAddresses;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Catalogs.GetRoasterById;
using CoffeePeek.Shops.Application.Features.CoffeeCatalog;
using CoffeePeek.Shops.Application.PublicAddresses;
using Moq;

namespace CoffeePeek.ShopsService.Tests;

public sealed partial class DiscoveryHttpContractTests
{
    [Theory]
    [InlineData("/api/roasters/roast")]
    [InlineData("/api/roasters/by-slug/roast")]
    public async Task RoasterDetails_IncludeInitialShelfAndKeepExistingFields(string url)
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        addresses.Setup(a => a.ResolveAsync(PublicAddressKind.Roaster, "roast", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PublicAddressMetadata(id, "roast", "/roasters/roast", 1));
        bus.Setup(b => b.InvokeAsync<Response<RoasterDetailsDto>>(It.IsAny<GetRoasterByIdQuery>(),
                It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(Response<RoasterDetailsDto>.Success(new() { Id = id, Name = "Roast", CoffeeProductsCount = 42 }));
        catalog.Setup(c => c.RoasterOverviewAsync("roast", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CoffeeRoasterOverviewDto([], 12));
        catalog.Setup(c => c.RoasterShelfAsync("roast", 0, 9, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ShelfPage());

        using var response = await client.GetAsync(url, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("data");
        Assert.Equal("Roast", data.GetProperty("name").GetString());
        Assert.Equal(42, data.GetProperty("coffeeProductsCount").GetInt32());
        Assert.Equal(12, data.GetProperty("availableCoffeeProducts").GetInt32());
        var shelf = data.GetProperty("coffeeShelf");
        Assert.Equal(9, shelf.GetProperty("initialLimit").GetInt32());
        Assert.Equal(18, shelf.GetProperty("pageSize").GetInt32());
        Assert.Equal("version-1", shelf.GetProperty("shelfVersion").GetString());
        var bag = shelf.GetProperty("items")[0];
        Assert.Equal(250, bag.GetProperty("weightGrams").GetInt32());
        Assert.Equal("BYN", bag.GetProperty("currency").GetString());
    }

    [Fact]
    public async Task RoasterShelf_ContinuationUsesVersionAndIsNeverCached()
    {
        var ct = TestContext.Current.CancellationToken;
        catalog.Setup(c => c.RoasterShelfAsync("roast", 9, 18, "version-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ShelfPage() with { Offset = 9, Limit = 18 });
        for (var i = 0; i < 2; i++)
        {
            using var response = await client.GetAsync("/api/roasters/roast/coffees?offset=9&limit=18&shelfVersion=version-1", ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            var data = (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("data");
            Assert.Equal(9, data.GetProperty("offset").GetInt32());
            Assert.Equal("version-1", data.GetProperty("shelfVersion").GetString());
        }
        catalog.Verify(c => c.RoasterShelfAsync("roast", 9, 18, "version-1", It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task RoasterShelf_ChangedVersionHasExplicitConflictCode()
    {
        catalog.Setup(c => c.RoasterShelfAsync("roast", 9, 18, "old", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CoffeeShelfChangedException());
        var ct = TestContext.Current.CancellationToken;
        using var response = await client.GetAsync("/api/roasters/roast/coffees?offset=9&shelfVersion=old", ct);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("coffee_shelf_changed", (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task RoasterShelf_UnknownRoasterIs404()
    {
        using var response = await client.GetAsync("/api/roasters/missing/coffees", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task RoasterShelf_InvalidNumberIs400BeforeReader()
    {
        using var response = await client.GetAsync("/api/roasters/roast/coffees?offset=invalid", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        catalog.Verify(c => c.RoasterShelfAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(),
            It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static RoasterCoffeeShelfPageDto ShelfPage() => new(
        [new(Guid.NewGuid(), "coffee", "/coffees/coffee", "Coffee", new("card", null, null, null),
            "Эфиопия · Мытая", 32m, "BYN", 250)], [], 12, 0, 9, true, "version-1", null);
}
