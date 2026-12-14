using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

public sealed partial class LoyaltyProgramsLiveTests
{
    private const string Api = "/api/loyalty";

    [Fact]
    public async Task StaffCheckoutThroughRealGatewayAndPostgresRecoversLostConfirmAndNeverAwardsTwice()
    {
        var s = await Setup();
        Guid staff = Guid.NewGuid(), member = Guid.NewGuid(), outsider = Guid.NewGuid();
        await using var host = await LoyaltyFixtureHost.StartAsync(fixture, clock, new HashSet<Guid> { s.Seed.Owner, staff, member, outsider }, Ct);
        var ids = await ProvisionApiActors(host, s, staff, member, clock);
        using var visitor = host.Client(member);
        using var cashier = host.Client(staff);
        using var anonymous = host.Client();
        using var unrelated = host.Client(outsider);
        using var deniedAnonymous = await anonymous.GetAsync(Api + "/work/access", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, deniedAnonymous.StatusCode);

        var accrual = await LoyaltyFixtureHost.DataAsync(visitor, Api + "/presentations",
            new { requestId = Guid.NewGuid(), ids.MembershipId, purpose = "Accrual" }, Ct);
        var token = accrual.GetProperty("token").GetString();
        var access = await LoyaltyFixtureHost.DataAsync(cashier, Api + "/work/access", null, Ct);
        var point = access.EnumerateArray().Single(row => row.GetProperty("pointId").GetGuid() == ids.PointId);
        Assert.False(string.IsNullOrWhiteSpace(point.GetProperty("displayName").GetString()));
        var preview = await LoyaltyFixtureHost.DataAsync(cashier, Api + "/work/presentations/resolve",
            new { token, ids.PointId }, Ct);
        var drink = preview.GetProperty("registerDrinks").EnumerateArray()
            .Single(row => row.GetProperty("id").GetGuid() == s.Seed.Drink);
        Assert.False(string.IsNullOrWhiteSpace(drink.GetProperty("nameRu").GetString()));
        using var deniedPreview = await unrelated.PostAsJsonAsync(Api + "/work/presentations/resolve", new { token, ids.PointId }, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, deniedPreview.StatusCode);
        var basket = new { requestId = Guid.NewGuid(), clientOrderId = Guid.NewGuid(), presentationToken = token,
            ids.PointId, lines = new[] { new { lineId = Guid.NewGuid(), drinkDefinitionId = s.Seed.Drink, quantity = 6 } },
            selectedBenefit = new { kind = "None" } };
        // The unauthorized actor really has a (synthetic) JWT, and cannot bypass point auth with a header.
        unrelated.DefaultRequestHeaders.TryAddWithoutValidation(GatewayHeaderConsts.XUserId, staff.ToString());
        using var deniedOutsider = await unrelated.PostAsJsonAsync(Api + "/work/orders/quotes", basket, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, deniedOutsider.StatusCode);

        var quote = await LoyaltyFixtureHost.DataAsync(cashier, Api + "/work/orders/quotes", basket, Ct);
        Assert.Equal("Reserved", quote.GetProperty("state").GetString());
        var replay = await LoyaltyFixtureHost.DataAsync(cashier, Api + "/work/orders/quotes", basket, Ct);
        Assert.Equal(quote.GetProperty("quoteId").GetGuid(), replay.GetProperty("quoteId").GetGuid());
        Assert.Equal(quote.GetProperty("expiresAt").GetDateTime(), replay.GetProperty("expiresAt").GetDateTime());
        Assert.Equal(6, quote.GetProperty("normalizedLines")[0].GetProperty("stampUnits").GetInt32());
        Assert.Equal(1, quote.GetProperty("issuedRewardPreview")[0].GetProperty("count").GetInt32());
        var walletBefore = await LoyaltyFixtureHost.DataAsync(visitor, Api + "/me/wallet", null, Ct);
        Assert.Equal(0, walletBefore.GetProperty("cards")[0].GetProperty("progress").GetInt32());
        Assert.Empty(walletBefore.GetProperty("coupons").EnumerateArray());

        var order = quote.GetProperty("orderId").GetGuid();
        var workPath = Api + $"/work/orders/{order}";
        var payment = new { requestId = Guid.NewGuid(), quoteId = quote.GetProperty("quoteId").GetGuid(),
            quoteRevision = quote.GetProperty("quoteRevision").GetInt32(), paymentConfirmed = true };
        using var interruptedClient = host.Client(staff, new LoseSuccessfulResponse());
        await Assert.ThrowsAsync<HttpRequestException>(() => interruptedClient.PostAsJsonAsync(workPath + "/confirm", payment, Ct));

        var recovered = await LoyaltyFixtureHost.DataAsync(cashier, workPath, null, Ct);
        Assert.Equal("Committed", recovered.GetProperty("state").GetString());
        var coupon = Assert.Single(recovered.GetProperty("issuedCoupons").EnumerateArray()).GetGuid();
        var again = await LoyaltyFixtureHost.DataAsync(cashier, workPath + "/confirm", payment, Ct);
        var operations = recovered.GetProperty("ledgerOperationIds").EnumerateArray().Select(x => x.GetGuid()).ToArray();
        Assert.Equal(operations, again.GetProperty("ledgerOperationIds").EnumerateArray().Select(x => x.GetGuid()).ToArray());
        var own = await LoyaltyFixtureHost.DataAsync(visitor, Api + $"/me/orders/{order}", null, Ct);
        Assert.Equal("Committed", own.GetProperty("state").GetString());
        using var forbiddenRead = await unrelated.GetAsync(workPath, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenRead.StatusCode);

        await RedeemThroughGateway(host, s, ids, member, staff, coupon);
        await using var db = fixture.Context(false);
        var entries = await db.Set<LoyaltyLedgerEntry>().Where(x => x.MembershipId == ids.MembershipId).ToArrayAsync(Ct);
        Assert.Equal(6, Assert.Single(entries, x => x.Kind == LoyaltyLedgerKind.StampCredit).StampDelta);
        Assert.Single(entries, x => x.Kind == LoyaltyLedgerKind.RewardIssued);
        Assert.Single(entries, x => x.Kind == LoyaltyLedgerKind.CouponRedeemed);
        Assert.Equal(LoyaltyCouponStatus.Used, (await ReadCoupon(coupon)).Status);
    }

    private async Task RedeemThroughGateway(LoyaltyFixtureHost host, SetupData s, FixtureActorData ids,
        Guid member, Guid staff, Guid coupon)
    {
        using var visitor = host.Client(member);
        using var cashier = host.Client(staff);
        var qr = await LoyaltyFixtureHost.DataAsync(visitor, Api + "/presentations",
            new { requestId = Guid.NewGuid(), ids.MembershipId, purpose = "Redeem", couponId = coupon }, Ct);
        var line = Guid.NewGuid();
        var preview = await LoyaltyFixtureHost.DataAsync(cashier, Api + "/work/orders/quotes",
            new { requestId = Guid.NewGuid(), clientOrderId = Guid.NewGuid(), presentationToken = qr.GetProperty("token").GetString(),
                ids.PointId, lines = new[] { new { lineId = line, drinkDefinitionId = s.Seed.Drink, quantity = 1 } },
                selectedBenefit = new { kind = "ExistingCoupon", couponId = coupon, lineId = line } }, Ct);
        Assert.Equal(1, preview.GetProperty("normalizedLines")[0].GetProperty("freeUnits").GetInt32());
        Assert.Equal(0, preview.GetProperty("normalizedLines")[0].GetProperty("stampUnits").GetInt32());
        var order = preview.GetProperty("orderId").GetGuid();
        var done = await LoyaltyFixtureHost.DataAsync(cashier, Api + $"/work/orders/{order}/confirm",
            new { requestId = Guid.NewGuid(), quoteId = preview.GetProperty("quoteId").GetGuid(),
                quoteRevision = preview.GetProperty("quoteRevision").GetInt32(), paymentConfirmed = true }, Ct);
        Assert.Equal("Committed", done.GetProperty("state").GetString());
        Assert.Equal(coupon, done.GetProperty("redeemedCouponId").GetGuid());
    }

    private static async Task<FixtureActorData> ProvisionApiActors(LoyaltyFixtureHost host, SetupData s,
        Guid staff, Guid member, TimeProvider time)
    {
        using var owner = host.Client(s.Seed.Owner);
        using var cashier = host.Client(staff);
        using var visitor = host.Client(member);
        var business = s.Business.BusinessId;
        var invite = await LoyaltyFixtureHost.DataAsync(owner, Api + $"/owner/businesses/{business}/invitations",
            new { requestId = Guid.NewGuid(), recipientUserId = staff, s.Business.PointIds,
                expiresAtUtc = time.GetUtcNow().UtcDateTime.AddHours(1) }, Ct);
        var inviteId = invite.GetProperty("invitationId").GetGuid();
        await LoyaltyFixtureHost.DataAsync(cashier, Api + $"/invitations/{inviteId}/accept",
            new { businessId = business, requestId = Guid.NewGuid(), oneTimeToken = invite.GetProperty("oneTimeToken").GetString() }, Ct);
        var access = await LoyaltyFixtureHost.DataAsync(cashier, Api + "/work/access", null, Ct);
        var point = Assert.Single(access.EnumerateArray()).GetProperty("pointId").GetGuid();
        var card = await LoyaltyFixtureHost.DataAsync(visitor, Api + $"/programs/{s.Program.ProgramId}/memberships", new { requestId = Guid.NewGuid() }, Ct);
        return new(point, card.GetProperty("membershipId").GetGuid());
    }

    private sealed record FixtureActorData(Guid PointId, Guid MembershipId);

    private sealed class LoseSuccessfulResponse() : DelegatingHandler(new HttpClientHandler())
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var response = await base.SendAsync(request, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            throw new HttpRequestException("Simulated loss of the successful confirm reply.");
        }
    }
}
