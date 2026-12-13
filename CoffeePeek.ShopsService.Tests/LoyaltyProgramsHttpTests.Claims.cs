using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Moq;

namespace CoffeePeek.ShopsService.Tests;

public sealed partial class LoyaltyProgramsHttpTests
{
    private static string ClaimPath(Guid id) => $"/api/loyalty/campaigns/{id}/claims";

    [Fact]
    public async Task CampaignClaimUsesSignedInActorAndRouteOnlyAndReturnsPrivateReceipt()
    {
        await using var f = await Fixture.Start(true, true, true, true);
        var id = Guid.NewGuid();
        var requestId = Guid.NewGuid();
        var now = new DateTime(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);
        var expected = new LoyaltyClaimedCouponDto(Guid.NewGuid(), Guid.NewGuid(), id, "Gift", LoyaltyCampaignKind.Gift,
            null, [Guid.NewGuid()], [Guid.NewGuid()], now, now.AddDays(1));
        f.Bus.Setup(x => x.InvokeAsync<Response<LoyaltyClaimedCouponDto>>(
                new ClaimLoyaltyCampaignCommand(f.Actor, id, requestId), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(Response<LoyaltyClaimedCouponDto>.Success(expected));
        using var request = f.Request(HttpMethod.Post, ClaimPath(id), new
        {
            requestId, campaignId = Guid.NewGuid(), actorId = Guid.NewGuid(), businessId = Guid.NewGuid(),
            membershipId = Guid.NewGuid(), role = "Owner", discountPercent = 100
        });
        using var response = await f.Client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var data = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("data");
        Assert.Equal(expected.CouponId, data.GetProperty("couponId").GetGuid());
        Assert.Equal(now, data.GetProperty("serverTime").GetDateTime());
        Assert.Equal(now.AddDays(1), data.GetProperty("expiresAt").GetDateTime());
        Assert.Equal(expected.PointIds[0], data.GetProperty("pointIds")[0].GetGuid());
        Assert.False(data.TryGetProperty("actorId", out _));
    }

    [Theory]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, false)]
    public async Task ClaimsRequireAuthAndAllGatesBeforeDispatch(bool program, bool access, bool qr, bool claims)
    {
        await using var f = await Fixture.Start(program, access, qr, claims);
        var path = ClaimPath(Guid.NewGuid());
        var body = new { requestId = Guid.NewGuid() };
        using var guest = await f.Client.PostAsJsonAsync(path, body, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, guest.StatusCode);
        using var request = f.Request(HttpMethod.Post, path, body);
        using var disabled = await f.Client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, disabled.StatusCode);
        Assert.Empty(f.Bus.Invocations);
    }

    [Theory]
    [InlineData("CAMPAIGN_LIMIT_REACHED")]
    [InlineData("IDEMPOTENCY_CONFLICT")]
    [InlineData("ALREADY_CLAIMED")]
    public async Task ClaimsPreserveActionableConflictCode(string error)
    {
        await using var f = await Fixture.Start(true, true, true, true);
        f.Bus.Setup(x => x.InvokeAsync<Response<LoyaltyClaimedCouponDto>>(It.IsAny<object>(),
            It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>())).ThrowsAsync(new ConflictException("Claim denied.", error));
        using var request = f.Request(HttpMethod.Post, ClaimPath(Guid.NewGuid()), new { requestId = Guid.NewGuid() });
        using var response = await f.Client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(error, (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errorCode").GetString());
    }
}
