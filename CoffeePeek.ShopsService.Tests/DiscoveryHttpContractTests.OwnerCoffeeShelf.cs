using System.Net;
using System.Text.Json;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Owner.CoffeeShelf;
using Moq;

namespace CoffeePeek.ShopsService.Tests;

public sealed partial class DiscoveryHttpContractTests
{
    private static string OwnerShelf(Guid id) => $"/api/owner/coffee-shops/{id}/coffee-shelf";

    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    public async Task OwnerCoffeeShelfRequiresAuthentication(string method)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), OwnerShelf(Guid.NewGuid()))
            { Content = Content("""{"items":[]}""") };
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        bus.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(null, 428)]
    [InlineData("*", 400)]
    [InlineData("-1", 400)]
    [InlineData("\"1\", \"2\"", 400)]
    [InlineData("W/\"3\"", 400)]
    public async Task OwnerCoffeeShelfRequiresSingleRevision(string? header, int status)
    {
        Authenticate(Guid.NewGuid(), RoleConsts.User);
        using var request = new HttpRequestMessage(HttpMethod.Put, OwnerShelf(Guid.NewGuid()))
            { Content = Content("""{"items":[]}""") };
        if (header != null) request.Headers.TryAddWithoutValidation("If-Match", header);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(status, (int)response.StatusCode);
        bus.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"items":[{"coffeeSlug":"test","weightGrams":250}]}""")]
    [InlineData("""{"items":[{"coffeeSlug":"test","weightGrams":250,"isAvailable":true,"price":10}]}""")]
    [InlineData("""{"items":[],"ownerUserId":"not-allowed"}""")]
    public async Task OwnerCoffeeShelfDisallowsImplicitStockAndUnrelatedWrites(string body)
    {
        Authenticate(Guid.NewGuid(), RoleConsts.User);
        client.DefaultRequestHeaders.TryAddWithoutValidation("If-Match", "\"1\"");
        using var response = await client.PutAsync(OwnerShelf(Guid.NewGuid()), Content(body), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        bus.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task OwnerCoffeeShelfUsesAuthenticatedActorAndProfileRevision()
    {
        var ct = TestContext.Current.CancellationToken;
        var actor = Guid.NewGuid();
        var id = Guid.NewGuid();
        Authenticate(actor, RoleConsts.User);
        bus.Setup(b => b.InvokeAsync<Response<OwnerCoffeeShelfDto>>(new GetOwnerCoffeeShelfQuery(id, actor),
                It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(Response<OwnerCoffeeShelfDto>.Success(new(7, [])));
        bus.Setup(b => b.InvokeAsync<Response<OwnerCoffeeShelfDto>>(It.Is<ReplaceOwnerCoffeeShelfCommand>(c =>
                c.OwnerUserId == actor && c.ShopId == id && c.ExpectedRevision == 7 &&
                c.Items.Single() == new ShopCoffeeShelfSelection("guji", 250, false)),
                It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(Response<OwnerCoffeeShelfDto>.Success(new(8, [new("guji", "Guji", 250, false)])));
        using var read = await client.GetAsync(OwnerShelf(id), ct);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.True(read.Headers.CacheControl!.NoStore);
        using var initial = JsonDocument.Parse(await read.Content.ReadAsStringAsync(ct));
        Assert.Equal(7, initial.RootElement.GetProperty("data").GetProperty("revision").GetInt64());

        client.DefaultRequestHeaders.TryAddWithoutValidation("If-Match", "\"7\"");
        using var write = await client.PutAsync(OwnerShelf(id),
            Content("""{"items":[{"coffeeSlug":"guji","weightGrams":250,"isAvailable":false}]}"""), ct);
        Assert.Equal(HttpStatusCode.OK, write.StatusCode);
        using var json = JsonDocument.Parse(await write.Content.ReadAsStringAsync(ct));
        var data = json.RootElement.GetProperty("data");
        Assert.Equal(8, data.GetProperty("revision").GetInt64());
        var item = Assert.Single(data.GetProperty("items").EnumerateArray());
        Assert.Equal("Guji", item.GetProperty("coffeeName").GetString());
        Assert.False(item.GetProperty("isAvailable").GetBoolean());
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Conflict)]
    public async Task OwnerCoffeeShelfPreservesMissingOrStaleResponse(HttpStatusCode status)
    {
        Authenticate(Guid.NewGuid(), RoleConsts.User);
        bus.Setup(b => b.InvokeAsync<Response<OwnerCoffeeShelfDto>>(It.IsAny<ReplaceOwnerCoffeeShelfCommand>(),
                It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(Response<OwnerCoffeeShelfDto>.Error(status, "test"));
        client.DefaultRequestHeaders.TryAddWithoutValidation("If-Match", "\"1\"");
        using var response = await client.PutAsync(OwnerShelf(Guid.NewGuid()), Content("""{"items":[]}"""),
            TestContext.Current.CancellationToken);
        Assert.Equal(status, response.StatusCode);
    }
}
