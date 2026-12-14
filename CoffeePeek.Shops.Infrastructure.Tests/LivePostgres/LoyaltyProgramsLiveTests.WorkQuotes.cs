using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

public sealed partial class LoyaltyProgramsLiveTests
{
    [Fact]
    public async Task WorkQuoteReplayKeepsTheOriginalHoldAndDoesNotRebindTheQr()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var member = await JoinForQr(s, db);
        var input = await Basket(db, s, member, 7);
        var store = Orders(db);
        await Assert.ThrowsAsync<ForbiddenException>(() => LoyaltyOrderHandler.Handle(input with { ActorId = member.ActorId }, store, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => LoyaltyOrderHandler.Handle(input with { PointId = Guid.NewGuid() }, store, Ct));
        var first = (await LoyaltyOrderHandler.Handle(input, store, Ct)).Data;
        var preview = Assert.Single(first.IssuedRewardPreview);
        Assert.Equal(1, preview.Count);
        Assert.Equal(Assert.Single(first.RuleSnapshots).RuleVersionId, preview.RuleVersionId);
        Assert.Empty(await db.Set<LoyaltyCoupon>().Where(x => x.SourceOrderId == first.OrderId).ToArrayAsync(Ct));
        Assert.False(await db.Set<LoyaltyLedgerEntry>().AnyAsync(x => x.OrderId == first.OrderId, Ct));
        clock.Now = clock.Now.AddMinutes(2);
        var replay = (await LoyaltyOrderHandler.Handle(input, store, Ct)).Data;
        Assert.Equal((first.OrderId, first.QuoteId, first.QuoteRevision, first.ExpiresAt),
            (replay.OrderId, replay.QuoteId, replay.QuoteRevision, replay.ExpiresAt));
        Assert.True(replay.ServerTime > first.ServerTime);
        var changed = input with { Lines = [input.Lines[0] with { Quantity = 8 }] };
        foreach (var request in new[] { changed, changed with { RequestId = Guid.NewGuid() } })
            Assert.Equal("IDEMPOTENCY_CONFLICT", (await Assert.ThrowsAsync<ConflictException>(() =>
                LoyaltyOrderHandler.Handle(request, store, Ct))).ErrorCode);
        clock.Now = first.ExpiresAt;
        Assert.Equal("QUOTE_EXPIRED", (await Assert.ThrowsAsync<ConflictException>(() =>
            LoyaltyOrderHandler.Handle(input, store, Ct))).ErrorCode);
    }

    [Fact]
    public async Task ReplacementRequiresNewIdentityAndQrAndOldPaidConfirmationGoesOnlyToReview()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var member = await JoinForQr(s, db);
        var coupon = await Claim(db, s, member);
        var input = await RedeemBasket(db, s, member, coupon.CouponId, 2);
        var store = Orders(db);
        var first = (await LoyaltyOrderHandler.Handle(input, store, Ct)).Data;
        var repeatedToken = input with { RequestId = Guid.NewGuid(), ClientOrderId = Guid.NewGuid() };
        Assert.Equal("ORDER_BUSY", (await Assert.ThrowsAsync<ConflictException>(() =>
            RedeemBasket(db, s, member, coupon.CouponId, 3))).ErrorCode);
        var cancelled = await LoyaltyOrderHandler.Handle(new CancelLoyaltyOrderCommand(input.ActorId, Guid.NewGuid(),
            first.OrderId, first.QuoteRevision), store, Ct);
        Assert.Equal("Cancelled", cancelled.Data.State);
        Assert.Equal("INVALID_PRESENTATION", (await Assert.ThrowsAsync<ValidationException>(() =>
            LoyaltyOrderHandler.Handle(repeatedToken, store, Ct))).ErrorCode);
        var next = await RedeemBasket(db, s, member, coupon.CouponId, 3);
        Assert.Equal("IDEMPOTENCY_CONFLICT", (await Assert.ThrowsAsync<ConflictException>(() =>
            LoyaltyOrderHandler.Handle(next with { ClientOrderId = input.ClientOrderId }, store, Ct))).ErrorCode);
        var second = (await LoyaltyOrderHandler.Handle(next, store, Ct)).Data;
        Assert.NotEqual(first.OrderId, second.OrderId);
        Assert.NotEqual(first.QuoteId, second.QuoteId);
        var oldPay = new ConfirmLoyaltyOrderCommand(input.ActorId, Guid.NewGuid(), first.OrderId, first.QuoteId, first.QuoteRevision, true);
        var late = (await LoyaltyOrderHandler.Handle(oldPay, store, Ct)).Data;
        Assert.Equal("ReviewRequired", late.State);
        Assert.NotNull(late.ReviewId);
        Assert.Empty(late.LedgerOperationIds);
        Assert.Equal(LoyaltyCouponStatus.Available, (await ReadCoupon(coupon.CouponId)).Status);
        var newPay = new ConfirmLoyaltyOrderCommand(next.ActorId, Guid.NewGuid(), second.OrderId, second.QuoteId, second.QuoteRevision, true);
        var committed = (await LoyaltyOrderHandler.Handle(newPay, store, Ct)).Data;
        Assert.Equal("Committed", committed.State);
        Assert.Equal(coupon.CouponId, committed.RedeemedCouponId);
    }
}
