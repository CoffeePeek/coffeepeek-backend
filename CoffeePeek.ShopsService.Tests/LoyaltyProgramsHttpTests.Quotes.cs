using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoffeePeek.Shops.Application.Features.Loyalty;
using Moq;

namespace CoffeePeek.ShopsService.Tests;

public sealed partial class LoyaltyProgramsHttpTests
{
    private const string QuotesPath = "/api/loyalty/work/orders/quotes";
    private static object QuoteBody(object selectedBenefit, Guid point, Guid line, Guid drink) =>
        new { requestId = Guid.NewGuid(), clientOrderId = Guid.NewGuid(), pointId = point, presentationToken = new string('a', 64),
            lines = new[] { new { lineId = line, drinkDefinitionId = drink, quantity = 7 } }, selectedBenefit };

    [Theory]
    [InlineData(true, true, true, false)]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, true, true)]
    public async Task QuoteRequiresTrustedIdentityAndAllFourSwitches(bool program, bool access, bool qr, bool orders)
    {
        await using var f = await Fixture.Start(program, access, qr, orders: orders);
        var body = QuoteBody(new { kind = "None" }, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        using var anonymous = await f.Client.PostAsJsonAsync(QuotesPath, body, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var request = f.Request(HttpMethod.Post, QuotesPath, body);
        using var response = await f.Client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Empty(f.Bus.Invocations);
    }

    [Theory]
    [InlineData("None", "None", 1)]
    [InlineData("ExistingCoupon", "UseExisting", 1)]
    [InlineData("EarnedReward", "UseEarned", 0)]
    public async Task QuoteDispatchesThroughStaticWolverineAndReturnsOnlyTheSafePreview(string kind, string outcome, int previews)
    {
        var store = new Mock<ILoyaltyOrderStore>(MockBehavior.Strict);
        await using var f = await Fixture.Start(true, true, true, orders: true, orderStore: store.Object);
        var point = Guid.NewGuid(); var line = Guid.NewGuid(); var drink = Guid.NewGuid(); var coupon = Guid.NewGuid();
        var rule = Guid.NewGuid(); var order = Guid.NewGuid(); var quoteId = Guid.NewGuid(); var now = DateTime.UtcNow;
        var existing = kind == "ExistingCoupon" ? new LoyaltyCouponSelection(coupon, line) : null;
        Guid? earned = kind == "EarnedReward" ? line : null;
        var benefit = kind switch
        {
            "ExistingCoupon" => (object)new { kind, couponId = coupon, lineId = line },
            "EarnedReward" => new { kind, lineId = line },
            _ => new { kind }
        };
        store.Setup(x => x.QuoteAsync(It.Is<LoyaltyQuoteInput>(i => i.ActorId == f.Actor && i.PointId == point &&
            i.RequestId != Guid.Empty && i.ClientOrderId != Guid.Empty && i.PresentationToken == new string('a', 64) &&
            i.Lines.Length == 1 && i.Lines[0] == new LoyaltyBasketLine(line, drink, 7) && i.ExistingCoupon == existing &&
            i.EarnedRewardLineId == earned), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LoyaltyQuote(order, quoteId, 1, point, now, now.AddMinutes(5), now,
                [new(rule, 1, 6, [drink], [drink], [point], false, 90)],
                new(0, [new(line, drink, 7, 6, 1, 6)], new(rule, 0, 6), new() { [1] = rule }, earned.HasValue ? 1 : null),
                existing));
        using var request = f.Request(HttpMethod.Post, QuotesPath + "?actorId=" + Guid.NewGuid(), QuoteBody(benefit, point, line, drink));
        using var response = await f.Client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var data = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("data");
        Assert.Equal(order, data.GetProperty("orderId").GetGuid());
        Assert.Equal(quoteId, data.GetProperty("quoteId").GetGuid());
        Assert.Equal(1, data.GetProperty("quoteRevision").GetInt32());
        Assert.Equal("Reserved", data.GetProperty("state").GetString());
        Assert.Equal(kind, data.GetProperty("selectedBenefit").GetProperty("kind").GetString());
        Assert.Equal(outcome, data.GetProperty("expectedCouponOutcome").GetProperty("kind").GetString());
        Assert.False(data.GetProperty("expectedCouponOutcome").TryGetProperty("couponId", out _));
        Assert.Equal(rule, data.GetProperty("cycles")[0].GetProperty("ruleVersionId").GetGuid());
        Assert.Equal(previews, data.GetProperty("issuedRewardPreview").GetArrayLength());
        if (previews > 0) Assert.Equal(drink, data.GetProperty("issuedRewardPreview")[0].GetProperty("rewardDrinkDefinitionIds")[0].GetGuid());
        foreach (var key in new[] { "actorId", "membershipId", "presentationToken", "plan", "price", "receipt", "issuedCoupons", "ledgerOperationIds" })
            Assert.False(data.TryGetProperty(key, out _));
        store.VerifyAll();
    }

    [Fact]
    public async Task InvalidTaggedBenefitsAreRejectedBeforeDispatchWithoutEchoingTheRequest()
    {
        await using var f = await Fixture.Start(true, true, true, orders: true);
        var line = Guid.NewGuid(); var coupon = Guid.NewGuid(); var point = Guid.NewGuid(); var drink = Guid.NewGuid();
        foreach (var selection in new object[]
        {
            new { kind = "Unknown" }, new { kind = "none" }, new { kind = "None", lineId = line },
            new { kind = "None", couponId = (Guid?)null }, new { kind = "EarnedReward", couponId = coupon, lineId = line },
            new { kind = "EarnedReward", lineId = Guid.Empty }, new { kind = "EarnedReward", lineId = 12 },
            new { kind = "ExistingCoupon", lineId = line }, new { kind = "ExistingCoupon", couponId = coupon },
            new { kind = "ExistingCoupon", couponId = coupon, lineId = line, discountPercent = 100 }
        })
        {
            using var request = f.Request(HttpMethod.Post, QuotesPath, QuoteBody(selection, point, line, drink));
            using var response = await f.Client.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var error = await response.Content.ReadAsStringAsync(Ct);
            Assert.Contains("INVALID_REQUEST", error);
            Assert.DoesNotContain(new string('a', 64), error);
        }
        Assert.Empty(f.Bus.Invocations);
    }
}
