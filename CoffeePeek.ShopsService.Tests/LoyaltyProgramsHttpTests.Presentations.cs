using System.Net;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.ShopsService.Controllers.Loyalty;
using Moq;

namespace CoffeePeek.ShopsService.Tests;

public sealed partial class LoyaltyProgramsHttpTests
{
    private const string IssuePath = "/api/loyalty/presentations";
    private const string ResolvePath = "/api/loyalty/work/presentations/resolve";

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public async Task PresentationRoutesArePrivateAndEachSwitchFailsClosed(bool programs, bool access, bool presentations)
    {
        await using var f = await Fixture.Start(programs, access, presentations);
        foreach (var (path, body) in new (string, object?)[]
        {
            (IssuePath, new { requestId = Guid.NewGuid(), membershipId = Guid.NewGuid(), purpose = "Accrual" }),
            (ResolvePath, new { token = "opaque", pointId = Guid.NewGuid() }),
            ($"/api/loyalty/me/orders/{Guid.NewGuid()}", null),
            ($"/api/loyalty/work/orders/{Guid.NewGuid()}", null)
        })
        {
            using var request = f.Request(body is null ? HttpMethod.Get : HttpMethod.Post, path, body);
            using var disabled = await f.Client.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, disabled.StatusCode);
            using var anonymous = new HttpRequestMessage(request.Method, path);
            using var denied = await f.Client.SendAsync(anonymous, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        }
        Assert.Empty(f.Bus.Invocations);
    }

    [Fact]
    public async Task PresentationEndpointsUseTrustedActorAndDoNotCacheOrPrintCodes()
    {
        await using var f = await Fixture.Start(true, true, true);
        f.Success<LoyaltyPresentationDto>(); f.Success<LoyaltyResolvedPresentationDto>(); f.Success<LoyaltyOrderOutcomeDto>();
        var requestId = Guid.NewGuid(); var membershipId = Guid.NewGuid(); var couponId = Guid.NewGuid();
        var pointId = Guid.NewGuid(); var orderId = Guid.NewGuid(); var actorId = Guid.NewGuid();
        const string token = "opaque-synthetic-code";
        foreach (var (path, body) in new (string, object?)[]
        {
            (IssuePath, new { requestId, membershipId, purpose = "Redeem", couponId, actorId }),
            (ResolvePath, new { token, pointId, actorId }),
            ($"/api/loyalty/me/orders/{orderId}?actorId={actorId}&work=true", null),
            ($"/api/loyalty/work/orders/{orderId}?actorId={actorId}&work=false", null)
        })
        {
            using var request = f.Request(body is null ? HttpMethod.Get : HttpMethod.Post, path, body);
            using var response = await f.Client.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
        }
        var resolve = new ResolveLoyaltyPresentationQuery(f.Actor, token, pointId);
        Verify<LoyaltyPresentationDto>(new IssueLoyaltyPresentationCommand(f.Actor, requestId, membershipId, "Redeem", couponId));
        Verify<LoyaltyResolvedPresentationDto>(resolve);
        Verify<LoyaltyOrderOutcomeDto>(new GetLoyaltyOrderQuery(f.Actor, orderId, false));
        Verify<LoyaltyOrderOutcomeDto>(new GetLoyaltyOrderQuery(f.Actor, orderId, true));
        Assert.DoesNotContain(token, resolve.ToString());
        Assert.DoesNotContain(token, new ResolveLoyaltyPresentationRequest(token, pointId).ToString());
        Assert.DoesNotContain(token, new LoyaltyPresentationDto(token, default, default).ToString());

        void Verify<T>(object command) => f.Bus.Verify(x => x.InvokeAsync<Response<T>>(command,
            It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
    }

    [Fact]
    public async Task DeniedIssueIncludesRetryAfterWithoutBlockingIndependentScanLimit()
    {
        await using var f = await Fixture.Start(true, true, true);
        f.Success<LoyaltyPresentationDto>(); f.Success<LoyaltyResolvedPresentationDto>();
        for (var i = 0; i <= 10; i++)
        {
            using var request = f.Request(HttpMethod.Post, IssuePath,
                new { actorId = Guid.NewGuid(), requestId = Guid.NewGuid(), membershipId = Guid.NewGuid(), purpose = "Accrual" });
            using var response = await f.Client.SendAsync(request, Ct);
            Assert.Equal(i == 10 ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK, response.StatusCode);
            if (i == 10) Assert.True(response.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        }
        using var scan = f.Request(HttpMethod.Post, ResolvePath, new { token = "opaque", pointId = Guid.NewGuid() });
        using var result = await f.Client.SendAsync(scan, Ct);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.Equal(11, f.Bus.Invocations.Count);
    }
}
