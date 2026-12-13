using System.Net;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Owner.CoffeeShelf;
using Moq;

namespace CoffeePeek.ShopsService.Tests;

public sealed partial class DiscoveryHttpContractTests
{
    [Theory]
    [InlineData(null, 401)]
    [InlineData(RoleConsts.User, 403)]
    [InlineData(RoleConsts.Moderator, 403)]
    public async Task AdminShelfRejectsNonAdminBeforeLookup(string? role, int status)
    {
        if (role != null) Authenticate(Guid.NewGuid(), role);
        var url = $"/api/admin/shops/{Guid.NewGuid()}/coffee-shelf";
        var ct = TestContext.Current.CancellationToken;
        using var read = await client.GetAsync(url, ct);
        Assert.Equal(status, (int)read.StatusCode);
        client.DefaultRequestHeaders.TryAddWithoutValidation("If-Match", "\"4\"");
        using var write = await client.PutAsync(url, Content("""{"items":[]}"""), ct);
        Assert.Equal(status, (int)write.StatusCode);
        bus.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AdminShelfUsesAdminIdentityAndRejectsMissingOrStaleRevision()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        var user = Guid.NewGuid();
        var url = $"/api/admin/shops/{id}/coffee-shelf";
        Authenticate(user, RoleConsts.Admin);
        bus.Setup(b => b.InvokeAsync<Response<OwnerCoffeeShelfDto>>(new GetAdminCoffeeShelfQuery(id, user),
                It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(Response<OwnerCoffeeShelfDto>.Success(new(2, [])));
        bus.Setup(b => b.InvokeAsync<Response<OwnerCoffeeShelfDto>>(It.Is<ReplaceAdminCoffeeShelfCommand>(x =>
                    x.ShopId == id && x.AdminUserId == user && x.ExpectedRevision == 2 && x.Items.Length == 0),
                It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(Response<OwnerCoffeeShelfDto>.Error(HttpStatusCode.Conflict, "stale"));
        using var read = await client.GetAsync(url, ct);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.True(read.Headers.CacheControl!.NoStore);
        using var missing = await client.PutAsync(url, Content("""{"items":[]}"""), ct);
        Assert.Equal(428, (int)missing.StatusCode);
        client.DefaultRequestHeaders.TryAddWithoutValidation("If-Match", "\"2\"");
        using var stale = await client.PutAsync(url, Content("""{"items":[]}"""), ct);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        bus.Verify(b => b.InvokeAsync<Response<OwnerCoffeeShelfDto>>(new GetAdminCoffeeShelfQuery(id, user),
            It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
        bus.Verify(b => b.InvokeAsync<Response<OwnerCoffeeShelfDto>>(It.IsAny<ReplaceAdminCoffeeShelfCommand>(),
            It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
        bus.VerifyNoOtherCalls();
    }
}
