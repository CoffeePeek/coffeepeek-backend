using System.Net;
using System.Net.Http.Json;
using System.Text;
using CoffeePeek.Contract.Dtos.Discovery;
using CoffeePeek.Shops.Application.Features.CoffeeShop.GetShopsInBounds;
using CoffeePeek.Shared.Kernel.Response;
using Moq;
namespace CoffeePeek.ShopsService.Tests;
public sealed partial class DiscoveryHttpContractTests
{
    [Theory]
    [InlineData(0)] [InlineData(5)]
    public async Task CoffeeWave_InvalidFiltersReturn400BeforeQuery(int wave)
    {
        var search = await client.PostAsync("/api/v1/coffee-shops/search", new StringContent(
            "{\"filters\":{\"coffeeWave\":" + wave + "}}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, search.StatusCode);
        var map = await client.PostAsync("/api/v1/coffee-shops/map", new StringContent(
            "{\"bounds\":{\"minLat\":53,\"minLon\":27,\"maxLat\":54,\"maxLon\":28},\"zoom\":16,\"filters\":{\"coffeeWave\":" + wave + "}}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, map.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/Map?minLat=53&minLon=27&maxLat=54&maxLon=28&coffeeWave=" + wave)).StatusCode);
        queries.Verify(q => q.SearchShopsAsync(It.IsAny<CoffeeShopSearchRequest>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
        queries.Verify(q => q.MapShopsAsync(It.IsAny<CoffeeShopMapRequest>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
    }
    [Theory]
    [InlineData(null)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public async Task CoffeeWave_SearchPassesNullableFilterToQuery(int? wave)
    {
        queries.Setup(q => q.SearchShopsAsync(It.IsAny<CoffeeShopSearchRequest>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new CoffeeShopPage());
        var response = await client.PostAsJsonAsync("/api/v1/coffee-shops/search", new CoffeeShopSearchRequest { Filters = new() { CoffeeWave = wave } });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        queries.Verify(q => q.SearchShopsAsync(It.Is<CoffeeShopSearchRequest>(r => r.Filters!.CoffeeWave == wave), null, It.IsAny<CancellationToken>()), Times.Once);
    }
    [Fact]
    public async Task CoffeeWave_LegacyMapForwardsWaveToQuery()
    {
        bus.Setup(b => b.InvokeAsync<Response<GetShopsInBoundsResponse>>(It.IsAny<GetShopsInBoundsQuery>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(Response<GetShopsInBoundsResponse>.Success(new GetShopsInBoundsResponse([])));
        var response = await client.GetAsync("/api/Map?minLat=53&minLon=27&maxLat=54&maxLon=28&coffeeWave=3");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        bus.Verify(b => b.InvokeAsync<Response<GetShopsInBoundsResponse>>(It.Is<GetShopsInBoundsQuery>(q => q.CoffeeWave == 3), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
    }
}
