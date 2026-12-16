using System.Net;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Loyalty;
using Moq;

namespace CoffeePeek.ShopsService.Tests;

public sealed partial class LoyaltyProgramsHttpTests
{
    [Fact]
    public async Task CheckinEndpointsUseTrustedActorAndDoNotCacheCodes()
    {
        await using var f = await Fixture.Start();
        f.Success<LoyaltyCheckinDto>();
        var checkInAttemptId = Guid.NewGuid();
        var coffeeShopId = Guid.NewGuid();
        var actorId = Guid.NewGuid();
        const string token = "synthetic";
        foreach (var (path, body) in new (string, object?)[]
        {
            ("/api/loyalty/checkins", new { checkInAttemptId, coffeeShopId, actorId }),
            ("/api/loyalty/work/checkins/scan", new { coffeeShopId, token, actorId }),
            ($"/api/loyalty/me/checkins/{checkInAttemptId}?actorId={actorId}", null)
        })
        {
            using var request = f.Request(body is null ? HttpMethod.Get : HttpMethod.Post, path, body);
            using var response = await f.Client.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
        }
        Verify(new(f.Actor, checkInAttemptId, coffeeShopId, null));
        Verify(new(f.Actor, Guid.Empty, coffeeShopId, token));
        Verify(new(f.Actor, checkInAttemptId, Guid.Empty, null, true));

        void Verify(LoyaltyCheckinCommand command) => f.Bus.Verify(x => x.InvokeAsync<Response<LoyaltyCheckinDto>>(
            command, It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
    }
}
