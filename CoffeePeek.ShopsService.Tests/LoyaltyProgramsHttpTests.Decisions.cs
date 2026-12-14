using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Loyalty;
using Moq;

namespace CoffeePeek.ShopsService.Tests;

public sealed partial class LoyaltyProgramsHttpTests
{
    private static string DecisionPath(Guid order, string action) => $"/api/loyalty/work/orders/{order}/{action}";

    [Theory]
    [InlineData(true, true, true, false)]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, true)]
    public async Task OrderDecisionsRequireIdentityAndAllFourSwitches(bool program, bool access, bool qr, bool orders)
    {
        await using var f = await Fixture.Start(program, access, qr, orders: orders);
        foreach (var action in new[] { "confirm", "cancel" })
        {
            var path = DecisionPath(Guid.NewGuid(), action);
            var body = DecisionBody(action, Guid.NewGuid(), Guid.NewGuid());
            using var guest = await f.Client.PostAsJsonAsync(path, body, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, guest.StatusCode);
            using var request = f.Request(HttpMethod.Post, path, body);
            using var disabled = await f.Client.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, disabled.StatusCode);
        }
        Assert.Empty(f.Bus.Invocations);
    }

    private static object DecisionBody(string action, Guid requestId, Guid quoteId) =>
        action == "confirm" ? new { requestId, quoteId, quoteRevision = 1, paymentConfirmed = true } :
            new { requestId, quoteRevision = 1 };

    private static LoyaltyOrderOutcomeDto Outcome(Guid order, string state) =>
        new(order, state, DateTime.UtcNow, DateTime.UtcNow.AddMinutes(1), [], null, [], null, null, null);

    [Theory]
    [InlineData("confirm", "Committed")]
    [InlineData("confirm", "ReviewRequired")]
    [InlineData("cancel", "Cancelled")]
    [InlineData("cancel", "Expired")]
    public async Task DecisionsUseSignedIdentityAndNeverExposeTheOrderSnapshot(string action, string state)
    {
        await using var f = await Fixture.Start(true, true, true, orders: true);
        var order = Guid.NewGuid(); var requestId = Guid.NewGuid(); var quoteId = Guid.NewGuid();
        object command = action == "confirm" ? new ConfirmLoyaltyOrderCommand(f.Actor, requestId, order, quoteId, 1, true)
            : new CancelLoyaltyOrderCommand(f.Actor, requestId, order, 1);
        var result = Outcome(order, state);
        f.Bus.Setup(x => x.InvokeAsync<Response<LoyaltyOrderOutcomeDto>>(command, It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(Response<LoyaltyOrderOutcomeDto>.Success(result));
        for (var i = 0; i < 2; i++)
        {
            using var request = f.Request(HttpMethod.Post, DecisionPath(order, action) + "?actorId=" + Guid.NewGuid(),
                DecisionBody(action, requestId, quoteId));
            using var response = await f.Client.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            var data = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("data");
            Assert.Equal(order, data.GetProperty("orderId").GetGuid());
            Assert.Equal(state, data.GetProperty("state").GetString());
            Assert.Equal(result.ServerTime, data.GetProperty("serverTime").GetDateTime());
            foreach (var key in new[] { "actorId", "quoteId", "grantId", "presentationToken", "snapshot", "fingerprint" })
                Assert.False(data.TryGetProperty(key, out _));
        }
        f.Bus.Verify(x => x.InvokeAsync<Response<LoyaltyOrderOutcomeDto>>(command, It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Exactly(2));
    }

    [Fact]
    public async Task OrderWritesReachStaticHandlersWithoutOpeningASecondTransaction()
    {
        var store = new Mock<ILoyaltyOrderStore>(MockBehavior.Strict);
        await using var f = await Fixture.Start(true, true, true, orders: true, orderStore: store.Object);
        var order = Guid.NewGuid(); var quote = Guid.NewGuid(); var payId = Guid.NewGuid(); var cancelId = Guid.NewGuid();
        var confirmed = Outcome(order, "Committed");
        store.Setup(x => x.ConfirmAsync(new LoyaltyOrderDecision(f.Actor, payId, order, quote, 1), true,
            It.IsAny<CancellationToken>())).ReturnsAsync(confirmed);
        store.Setup(x => x.CancelAsync(new LoyaltyOrderDecision(f.Actor, cancelId, order, null, 1),
            It.IsAny<CancellationToken>())).ReturnsAsync(confirmed);
        using var pay = f.Request(HttpMethod.Post, DecisionPath(order, "confirm"), DecisionBody("confirm", payId, quote));
        using var paid = await f.Client.SendAsync(pay, Ct);
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        using var cancel = f.Request(HttpMethod.Post, DecisionPath(order, "cancel"), DecisionBody("cancel", cancelId, default));
        using var conflict = await f.Client.SendAsync(cancel, Ct);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        store.VerifyAll();
    }

    [Fact]
    public async Task OrderLimitsLeaveCapacityForConfirmationAfterExcessCancellations()
    {
        await using var f = await Fixture.Start(true, true, true, orders: true);
        var order = Guid.NewGuid();
        f.Bus.Setup(x => x.InvokeAsync<Response<LoyaltyOrderOutcomeDto>>(It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(Response<LoyaltyOrderOutcomeDto>.Success(Outcome(order, "Cancelled")));
        for (var i = 0; i <= 60; i++)
        {
            using var request = f.Request(HttpMethod.Post, DecisionPath(order, "cancel"), DecisionBody("cancel", Guid.NewGuid(), default));
            using var response = await f.Client.SendAsync(request, Ct);
            Assert.Equal(i == 60 ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK, response.StatusCode);
            if (i == 60) Assert.True(response.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        }
        f.Bus.Setup(x => x.InvokeAsync<Response<LoyaltyOrderOutcomeDto>>(It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(Response<LoyaltyOrderOutcomeDto>.Success(Outcome(order, "Committed")));
        using var payment = f.Request(HttpMethod.Post, DecisionPath(order, "confirm"), DecisionBody("confirm", Guid.NewGuid(), Guid.NewGuid()));
        using var success = await f.Client.SendAsync(payment, Ct);
        Assert.Equal(HttpStatusCode.OK, success.StatusCode);
    }

    [Fact]
    public async Task InvalidDecisionsNeverReachTheWriter()
    {
        await using var f = await Fixture.Start(true, true, true, orders: true);
        var requestId = Guid.NewGuid(); var quoteId = Guid.NewGuid();
        foreach (var (action, body) in new (string, object)[]
        {
            ("confirm", new { requestId, quoteId, quoteRevision = 1 }),
            ("confirm", new { requestId, quoteId, quoteRevision = 1, paymentConfirmed = false }),
            ("confirm", new { requestId, quoteRevision = 1, paymentConfirmed = true }),
            ("confirm", new { requestId, quoteId, quoteRevision = 1, paymentConfirmed = true, actorId = Guid.NewGuid() }),
            ("cancel", new { requestId, quoteRevision = 1, quoteId }),
            ("cancel", new { requestId, quoteRevision = 1, paymentConfirmed = true }),
            ("cancel", new { requestId, quoteRevision = 0 }),
            ("cancel", new { requestId = Guid.Empty, quoteRevision = 1 })
        })
        {
            using var request = f.Request(HttpMethod.Post, DecisionPath(Guid.NewGuid(), action), body);
            using var response = await f.Client.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("INVALID_REQUEST", (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errorCode").GetString());
        }
        Assert.Empty(f.Bus.Invocations);
    }

    [Theory]
    [InlineData("Committed")]
    [InlineData("ReviewRequired")]
    public async Task CannotReportACommittedOrDisputedOrderAsCancelled(string state)
    {
        await using var f = await Fixture.Start(true, true, true, orders: true);
        var order = Guid.NewGuid();
        f.Bus.Setup(x => x.InvokeAsync<Response<LoyaltyOrderOutcomeDto>>(It.IsAny<CancelLoyaltyOrderCommand>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(Response<LoyaltyOrderOutcomeDto>.Success(Outcome(order, state)));
        using var request = f.Request(HttpMethod.Post, DecisionPath(order, "cancel"), DecisionBody("cancel", Guid.NewGuid(), default));
        using var response = await f.Client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("ORDER_BUSY", (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errorCode").GetString());
    }

    [Theory]
    [InlineData("confirm")]
    [InlineData("cancel")]
    public async Task RevokedStaffNeverReceivePriorReceipts(string action)
    {
        await using var f = await Fixture.Start(true, true, true, orders: true);
        f.Bus.Setup(x => x.InvokeAsync<Response<LoyaltyOrderOutcomeDto>>(It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ThrowsAsync(new ForbiddenException("Revoked.", "WORK_ACCESS_REVOKED"));
        using var request = f.Request(HttpMethod.Post, DecisionPath(Guid.NewGuid(), action), DecisionBody(action, Guid.NewGuid(), Guid.NewGuid()));
        using var response = await f.Client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("WORK_ACCESS_REVOKED", (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errorCode").GetString());
    }
}
