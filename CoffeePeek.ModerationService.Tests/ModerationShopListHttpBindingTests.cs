using System.Net;
using System.Net.Http.Json;
using CoffeePeek.Moderation.Application.Features.Shop.GetAllModerationShops;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CoffeePeek.ModerationService.Tests;

public sealed class ModerationShopListHttpBindingTests
{
    [Fact]
    public async Task RepeatedCatalogIdsAndAddedFields_BindToTheActualQueueRequest()
    {
        var first = Guid.NewGuid(); var second = Guid.NewGuid(); var city = Guid.NewGuid();
        await WithServer(async client =>
        {
            var response = await client.GetAsync($"tests/moderation-shop-list?cityId={city}&equipmentIds={first}&equipmentIds={second}&priceRange=Moderate&type=Specialty&coffeeWave=3&latitude=53.9&longitude=27.5&radiusKm=3&minCompleteness=40&hasPhotos=true&sortBy=distance&sortDirection=asc", Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var request = await response.Content.ReadFromJsonAsync<GetAllModerationShopsQuery>(cancellationToken: Ct);
            Assert.NotNull(request);
            Assert.Equal(city, request.CityId);
            Assert.Equal(new[] { first, second }, request.EquipmentIds);
            Assert.Equal(CoffeePeek.Contract.Enums.PriceRange.Moderate, request.PriceRange);
            Assert.Equal(CoffeePeek.Contract.Enums.CoffeeShopType.Specialty, request.Type);
            Assert.Equal(3, request.CoffeeWave);
            Assert.Equal(53.9m, request.Latitude);
            Assert.Equal(3m, request.RadiusKm);
            Assert.Equal(40, request.MinCompleteness);
            Assert.True(request.HasPhotos);
            Assert.Equal("distance", request.SortBy);
            Assert.Equal("asc", request.SortDirection);
        });
    }

    [Theory]
    [InlineData("sortBy=unknown")]
    [InlineData("sortDirection=sideways")]
    [InlineData("latitude=100&longitude=27")]
    [InlineData("latitude=53.9")]
    [InlineData("radiusKm=3")]
    [InlineData("sortBy=distance")]
    [InlineData("minCompleteness=101")]
    [InlineData("type=99")]
    [InlineData("coffeeWave=0")]
    [InlineData("coffeeWave=5")]
    [InlineData("priceRange=99")]
    [InlineData("equipmentIds=00000000-0000-0000-0000-000000000000")]
    public Task InvalidAddedFilters_ReturnAutomaticBadRequest(string query) => WithServer(async client =>
    {
        var response = await client.GetAsync("tests/moderation-shop-list?" + query, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    });

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task WithServer(Func<HttpClient, Task> test)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddControllers().AddApplicationPart(typeof(ModerationShopListValidationProbeController).Assembly);
        await using var app = builder.Build();
        app.MapControllers();
        await app.StartAsync(Ct);
        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
        using var client = new HttpClient { BaseAddress = new Uri(addresses.Addresses.Single()) };
        await test(client);
        await app.StopAsync(Ct);
    }
}
