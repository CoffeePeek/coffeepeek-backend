using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Loyalty;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

public sealed partial class LoyaltyProgramsLiveTests
{
    private async Task<LoyaltyQuoteInput> RedeemBasket(ShopsDbContext db, SetupData s,
        IssueLoyaltyPresentationCommand member, Guid coupon, int quantity = 1)
    {
        var input = await Basket(db, s, member with { Purpose = "Redeem", CouponId = coupon }, quantity);
        return input with { ExistingCoupon = new(coupon, input.Lines.Single().LineId) };
    }

    private async Task<LoyaltyClaimedCouponDto> Claim(ShopsDbContext db, SetupData s,
        IssueLoyaltyPresentationCommand member, bool gift = true)
    {
        var campaign = await Offer(db, s, gift: gift);
        return await Store(db).ClaimAsync(new(member.ActorId, campaign.CampaignId, Guid.NewGuid()), Ct);
    }

    private async Task<LoyaltyCoupon> ReadCoupon(Guid coupon)
    {
        await using var verify = fixture.Context(false);
        return await verify.Set<LoyaltyCoupon>().SingleAsync(x => x.Id == coupon, Ct);
    }

    [Theory]
    [InlineData(true, false, 1, 0)]
    [InlineData(true, false, 2, 1)]
    [InlineData(false, false, 2, 1)]
    [InlineData(false, true, 2, 2)]
    public async Task CampaignRedeemsOnceWithOnlyEligiblePaidStamps(bool gift, bool countDiscounted, int units, int expected)
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var store = Store(db);
        if (countDiscounted)
        {
            var draft = await store.SaveDraftAsync(new(s.Seed.Owner, s.Business.BusinessId, s.Program.ProgramId,
                Guid.NewGuid(), s.Program.Revision, s.Program.Draft with { DiscountedAccrual = true }), Ct);
            await store.PublishProgramAsync(new(s.Seed.Owner, s.Business.BusinessId, s.Program.ProgramId,
                Guid.NewGuid(), draft.Revision), Ct);
        }
        var member = await JoinForQr(s, db);
        var coupon = await Claim(db, s, member, gift);
        var input = await RedeemBasket(db, s, member, coupon.CouponId, units);
        var orders = Orders(db);
        var quote = await orders.QuoteAsync(input, Ct);
        Assert.Equal(coupon.CouponId, quote.ExistingCoupon!.CouponId);
        Assert.Equal(expected, Assert.Single(quote.Plan.NormalizedLines).StampUnits);
        var reserved = Assert.Single((await store.GetWalletAsync(new(member.ActorId), Ct)).Coupons);
        Assert.Equal("Reserved", reserved.Status);
        Assert.False(reserved.CanPresent);
        Assert.Equal(LoyaltyCouponStatus.Available, (await ReadCoupon(coupon.CouponId)).Status);
        var decision = Decision(input, quote);
        await Assert.ThrowsAsync<ValidationException>(() => orders.ConfirmAsync(decision, false, Ct));
        clock.Now = clock.Now.AddMinutes(2);
        var replay = await orders.QuoteAsync(input, Ct);
        Assert.Equal(quote.QuoteId, replay.QuoteId);
        Assert.Equal(quote.ExpiresAt, replay.ExpiresAt);
        Assert.Equal(quote.CreatedAt.AddMinutes(5), replay.ExpiresAt);
        var result = await orders.ConfirmAsync(decision, true, Ct);
        Assert.Equal("Committed", result.State);
        Assert.Equal(expected, result.CardAfter!.Progress);
        Assert.Equal(coupon.CouponId, result.RedeemedCouponId);
        Assert.Empty(result.IssuedCoupons);
        Assert.Equal(result.LedgerOperationIds, (await orders.ConfirmAsync(decision, true, Ct)).LedgerOperationIds);
        var entries = await db.Set<LoyaltyLedgerEntry>().Where(x => x.OrderId == quote.OrderId).ToArrayAsync(Ct);
        Assert.Equal(expected, entries.Sum(x => x.StampDelta));
        Assert.Single(entries, x => x.Kind == LoyaltyLedgerKind.CouponRedeemed);
        Assert.Equal(LoyaltyCouponStatus.Used, (await ReadCoupon(coupon.CouponId)).Status);
        await Assert.ThrowsAsync<ConflictException>(() => RedeemBasket(db, s, member, coupon.CouponId));
        var outcome = await Qr(db).OutcomeAsync(new(member.ActorId, quote.OrderId, false), Ct);
        Assert.Equal(coupon.CouponId, outcome.RedeemedCouponId);
    }

    [Fact]
    public async Task EarnedGiftCanBeSpentAndAnotherEarnedButNeverUsedInTheSameBasket()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var member = await JoinForQr(s, db);
        var first = await Basket(db, s, member, 11);
        var orders = Orders(db);
        var earned = await orders.ConfirmAsync(Decision(first, await orders.QuoteAsync(first, Ct)), true, Ct);
        var gift = Assert.Single(earned.IssuedCoupons);
        var input = await RedeemBasket(db, s, member, gift, 2);
        await Assert.ThrowsAsync<ValidationException>(() => orders.QuoteAsync(input with { EarnedRewardLineId = input.Lines[0].LineId }, Ct));
        var quote = await orders.QuoteAsync(input, Ct);
        var result = await orders.ConfirmAsync(Decision(input, quote), true, Ct);
        Assert.Equal(0, result.CardAfter!.Progress);
        Assert.Equal(gift, result.RedeemedCouponId);
        var next = Assert.Single(result.IssuedCoupons);
        Assert.NotEqual(gift, next);
        Assert.Equal(LoyaltyCouponStatus.Available, (await ReadCoupon(next)).Status);
        Assert.Equal(LoyaltyCouponStatus.Used, (await ReadCoupon(gift)).Status);
    }

    [Fact]
    public async Task DifferentOrderKeysRaceForOneCouponAndConcurrentConfirmsNeverDoubleSpend()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var member = await JoinForQr(s, db);
        var coupon = await Claim(db, s, member);
        var input = await RedeemBasket(db, s, member, coupon.CouponId, 3);
        async Task<LoyaltyQuote?> Reserve()
        {
            await using var worker = fixture.Context(false);
            try
            {
                return await Orders(worker).QuoteAsync(input with { ClientOrderId = Guid.NewGuid(), RequestId = Guid.NewGuid() }, Ct);
            }
            catch (ValidationException error) when (error.ErrorCode == "INVALID_PRESENTATION") { return null; }
        }
        var results = await Task.WhenAll(Reserve(), Reserve(), Reserve());
        var quote = Assert.Single(results.OfType<LoyaltyQuote>());
        var busy = await Assert.ThrowsAsync<ConflictException>(() => RedeemBasket(db, s, member, coupon.CouponId));
        Assert.Equal("ORDER_BUSY", busy.ErrorCode);
        async Task<LoyaltyOrderOutcomeDto> Pay()
        {
            await using var worker = fixture.Context(false);
            return await Orders(worker).ConfirmAsync(Decision(input, quote), true, Ct);
        }
        var receipts = await Task.WhenAll(Pay(), Pay(), Pay());
        Assert.All(receipts, x => Assert.Equal(receipts[0].LedgerOperationIds, x.LedgerOperationIds));
        Assert.Equal(2, receipts[0].CardAfter!.Progress);
        Assert.Single(await db.Set<LoyaltyOrder>().Where(x => x.SelectedCouponId == coupon.CouponId).ToArrayAsync(Ct));
        Assert.Single(await db.Set<LoyaltyLedgerEntry>().Where(x => x.CouponId == coupon.CouponId &&
            x.Kind == LoyaltyLedgerKind.CouponRedeemed).ToArrayAsync(Ct));
        Assert.Equal(1, (await ReadCoupon(coupon.CouponId)).Revision);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AbandonedOrCancelledHoldReleasesButOldPaymentCannotConsumeNewReservation(bool cancel)
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var member = await JoinForQr(s, db);
        var coupon = await Claim(db, s, member);
        var input = await RedeemBasket(db, s, member, coupon.CouponId);
        var store = Orders(db);
        var original = await store.QuoteAsync(input, Ct);
        var decision = Decision(input, original);
        if (cancel) Assert.Equal("Cancelled", (await store.CancelAsync(decision, Ct)).State);
        else clock.Now = original.ExpiresAt;
        Assert.Equal("Available", Assert.Single((await Store(db).GetWalletAsync(new(member.ActorId), Ct)).Coupons).Status);
        var second = await RedeemBasket(db, s, member, coupon.CouponId);
        var next = await store.QuoteAsync(second, Ct);
        Assert.NotEqual(next.OrderId, original.OrderId);
        var late = await store.ConfirmAsync(decision with { RequestId = Guid.NewGuid() }, true, Ct);
        Assert.Equal("ReviewRequired", late.State);
        Assert.Equal(late.ReviewId, (await store.ConfirmAsync(decision with { RequestId = Guid.NewGuid() }, true, Ct)).ReviewId);
        Assert.Equal(LoyaltyCouponStatus.Available, (await ReadCoupon(coupon.CouponId)).Status);
        Assert.Equal("Committed", (await store.ConfirmAsync(Decision(second, next), true, Ct)).State);
        Assert.False(await db.Set<LoyaltyLedgerEntry>().AnyAsync(x => x.OrderId == original.OrderId, Ct));
    }

    [Fact]
    public async Task CouponExpiryBeforeHoldEndCannotBeExtendedByRetryOrLatePaidConfirmation()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var member = await JoinForQr(s, db);
        var coupon = await Claim(db, s, member);
        clock.Now = coupon.ExpiresAt.AddMinutes(-2);
        var input = await RedeemBasket(db, s, member, coupon.CouponId, 2);
        var store = Orders(db);
        var original = await store.QuoteAsync(input, Ct);
        Assert.Equal(coupon.ExpiresAt, original.ExpiresAt);
        clock.Now = coupon.ExpiresAt;
        Assert.Equal("QUOTE_EXPIRED", (await Assert.ThrowsAsync<ConflictException>(() => store.QuoteAsync(input, Ct))).ErrorCode);
        var result = await store.ConfirmAsync(Decision(input, original), true, Ct);
        Assert.Equal("ReviewRequired", result.State);
        Assert.Empty(result.LedgerOperationIds);
        Assert.Equal("Expired", Assert.Single((await Store(db).GetWalletAsync(new(member.ActorId), Ct)).Coupons).Status);
        Assert.False(await db.Set<LoyaltyLedgerEntry>().AnyAsync(x => x.OrderId == original.OrderId, Ct));
    }

    [Fact]
    public async Task StoppedCampaignAndPausedProgramHonorIssuedGiftWithoutAccruing()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var member = await JoinForQr(s, db);
        var offer = await Offer(db, s, gift: true);
        var store = Store(db);
        var granted = await store.ClaimAsync(new(member.ActorId, offer.CampaignId, Guid.NewGuid()), Ct);
        await store.StopCampaignAsync(new(s.Seed.Owner, offer.BusinessId, offer.CampaignId, Guid.NewGuid(), offer.Revision), Ct);
        await store.PauseProgramAsync(new(s.Seed.Owner, offer.BusinessId, offer.ProgramId, Guid.NewGuid(), s.Program.Revision, true), Ct);
        var input = await RedeemBasket(db, s, member, granted.CouponId, 3);
        var orders = Orders(db);
        var quote = await orders.QuoteAsync(input, Ct);
        Assert.Equal(0, Assert.Single(quote.Plan.NormalizedLines).StampUnits);
        var result = await orders.ConfirmAsync(Decision(input, quote), true, Ct);
        Assert.Equal(granted.CouponId, result.RedeemedCouponId);
        Assert.Single(result.LedgerOperationIds);
        Assert.Equal(0, result.CardAfter!.Progress);
    }
}
