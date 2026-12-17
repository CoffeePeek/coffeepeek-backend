using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Loyalty;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

public sealed partial class LoyaltyProgramsLiveTests
{
    [Fact]
    public async Task RedemptionOnlyAllowsTheOriginalMemberCouponShopAndCurrentWorkActor()
    {
        var s = await Setup();
        var other = await Setup();
        await using var db = fixture.Context(false);
        var member = await JoinForQr(s, db);
        var second = await JoinForQr(s, db);
        var coupon = await Claim(db, s, member);
        var otherCoupon = await Claim(db, s, second);
        await Assert.ThrowsAsync<NotFoundException>(() => RedeemBasket(db, s, second, coupon.CouponId));
        var input = await RedeemBasket(db, s, member, coupon.CouponId);
        var orders = Orders(db);
        await Assert.ThrowsAsync<ValidationException>(() => orders.QuoteAsync(input with
            { ActorId = other.Seed.Owner, PointId = other.Business.PointIds.Single() }, Ct));
        await Assert.ThrowsAsync<ForbiddenException>(() => orders.QuoteAsync(input with { ActorId = member.ActorId }, Ct));
        await Assert.ThrowsAsync<ValidationException>(() => orders.QuoteAsync(input with
            { ExistingCoupon = input.ExistingCoupon! with { CouponId = otherCoupon.CouponId } }, Ct));
        Assert.False(await db.Set<LoyaltyOrder>().AnyAsync(x => x.BusinessId == s.Business.BusinessId, Ct));

        var access = Access(db);
        var staff = Guid.NewGuid();
        var invite = await access.InviteAsync(new(s.Seed.Owner, s.Business.BusinessId, Guid.NewGuid(), staff,
            s.Business.PointIds, clock.Now.AddHours(1)), Ct);
        var grant = await access.AcceptAsync(new(staff, s.Business.BusinessId, invite.InvitationId,
            Guid.NewGuid(), invite.OneTimeToken!), Ct);
        var secondLine = new LoyaltyBasketLine(Guid.NewGuid(), s.Seed.Drink, 1);
        input = input with { ActorId = staff, Lines = [input.Lines[0], secondLine] };
        var quote = await orders.QuoteAsync(input, Ct);
        var conflict = await Assert.ThrowsAsync<ConflictException>(() => orders.QuoteAsync(input with
            { ExistingCoupon = input.ExistingCoupon! with { LineId = secondLine.LineId } }, Ct));
        Assert.Equal("IDEMPOTENCY_CONFLICT", conflict.ErrorCode);
        var decision = Decision(input, quote);
        await Assert.ThrowsAsync<NotFoundException>(() => orders.ConfirmAsync(decision with { ActorId = s.Seed.Owner }, true, Ct));
        await access.RevokeAsync(new(s.Seed.Owner, s.Business.BusinessId, grant.GrantId, Guid.NewGuid(), grant.Revision), Ct);
        await Assert.ThrowsAsync<ForbiddenException>(() => orders.ConfirmAsync(decision, true, Ct));
        await Assert.ThrowsAsync<ForbiddenException>(() => orders.QuoteAsync(input, Ct));
        Assert.Equal(LoyaltyCouponStatus.Available, (await ReadCoupon(coupon.CouponId)).Status);
        Assert.False(await db.Set<LoyaltyLedgerEntry>().AnyAsync(x => x.OrderId == quote.OrderId, Ct));
    }

    [Fact]
    public async Task EvenOwnerCannotApplyCouponAtSecondPointOfSameBusinessOutsidePublishedScope()
    {
        var seed = await Seed();
        await using var db = fixture.Context(false);
        var store = Store(db);
        var city = new City("Second redemption point");
        var other = ShopsLiveDatabase.NewShop("Second", city.Id);
        other.AssignOwner(seed.Owner);
        other.SetPublicSlug("loyalty-" + Guid.NewGuid().ToString("N"));
        db.AddRange(city, other);
        await db.SaveChangesAsync(Ct);
        var b = await store.CreateBusinessAsync(new(seed.Owner, Guid.NewGuid(), "Group", [seed.Shop.Id, other.Id]), Ct);
        var rules = new LoyaltyRuleInput("Rules", 6, [seed.Drink], [seed.Drink], b.PointIds);
        var draft = await store.CreateProgramAsync(new(seed.Owner, b.BusinessId, Guid.NewGuid(), rules), Ct);
        var program = await store.PublishProgramAsync(new(seed.Owner, b.BusinessId, draft.ProgramId, Guid.NewGuid(), 0), Ct);
        var s = new SetupData(seed, b, program);
        var offer = await store.CreateCampaignAsync(new(seed.Owner, b.BusinessId, program.ProgramId,
            Guid.NewGuid(), Terms(s) with { PointIds = [b.PointIds[0]] }), Ct);
        await store.PublishCampaignAsync(new(seed.Owner, b.BusinessId, offer.CampaignId, Guid.NewGuid(), 0), Ct);
        var member = await JoinForQr(s, db);
        var coupon = await store.ClaimAsync(new(member.ActorId, offer.CampaignId, Guid.NewGuid()), Ct);
        var code = await Qr(db).IssueAsync(member with { Purpose = "Redeem", CouponId = coupon.CouponId }, Ct);
        var line = new LoyaltyBasketLine(Guid.NewGuid(), seed.Drink, 1);
        var input = new LoyaltyQuoteInput(seed.Owner, Guid.NewGuid(), Guid.NewGuid(), code.Token,
            b.PointIds[1], [line], null, new(coupon.CouponId, line.LineId));
        await Assert.ThrowsAsync<ValidationException>(() => Orders(db).QuoteAsync(input, Ct));
        var valid = await Orders(db).QuoteAsync(input with { PointId = b.PointIds[0] }, Ct);
        Assert.Equal(b.PointIds[0], valid.PointId);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("state")]
    [InlineData("revision")]
    [InlineData("terms")]
    public async Task InvalidatedCouponQuoteAfterPaymentCreatesOnlyOneReview(string change)
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var member = await JoinForQr(s, db);
        var coupon = await Claim(db, s, member, gift: false);
        var input = await RedeemBasket(db, s, member, coupon.CouponId, 3);
        var orders = Orders(db);
        var quote = await orders.QuoteAsync(input, Ct);
        var selected = db.Set<LoyaltyCoupon>().Where(x => x.Id == coupon.CouponId);
        switch (change)
        {
            case "pause":
                await Store(db).PauseProgramAsync(new(s.Seed.Owner, s.Business.BusinessId,
                    s.Program.ProgramId, Guid.NewGuid(), s.Program.Revision, true), Ct);
                break;
            case "state":
                await selected.ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, LoyaltyCouponStatus.Voided), Ct);
                break;
            case "revision":
                await selected.ExecuteUpdateAsync(set => set.SetProperty(x => x.Revision, x => x.Revision + 1), Ct);
                break;
            case "terms":
                await selected.ExecuteUpdateAsync(set => set.SetProperty(x => x.DiscountPercent, 50m), Ct);
                break;
        }
        await Assert.ThrowsAsync<ConflictException>(() => orders.QuoteAsync(input, Ct));
        var late = await orders.ConfirmAsync(Decision(input, quote), true, Ct);
        Assert.Equal("ReviewRequired", late.State);
        Assert.NotNull(late.ReviewId);
        Assert.Equal(late.ReviewId, (await orders.ConfirmAsync(Decision(input, quote), true, Ct)).ReviewId);
        Assert.False(await db.Set<LoyaltyLedgerEntry>().AnyAsync(x => x.OrderId == quote.OrderId, Ct));
        Assert.NotEqual(LoyaltyCouponStatus.Used, (await ReadCoupon(coupon.CouponId)).Status);
        Assert.Equal(0, Assert.Single((await Store(db).GetWalletAsync(new(member.ActorId), Ct)).Cards).Progress);
    }

    [Fact]
    public async Task FinalReceiptFailureRollsBackCouponStampBalanceAndCycleGiftTogether()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var member = await JoinForQr(s, db);
        var coupon = await Claim(db, s, member);
        var input = await RedeemBasket(db, s, member, coupon.CouponId, 8);
        var quote = await Orders(db).QuoteAsync(input, Ct);
        var request = Decision(input, quote);
        await using (var worker = fixture.Context(false))
        {
            worker.SavingChanges += (_, _) =>
            {
                if (worker.ChangeTracker.Entries<LoyaltyOperationReceipt>()
                    .Any(x => x.State == EntityState.Added && x.Entity.RequestId == request.RequestId))
                    throw new IOException("Synthetic interruption at final receipt");
            };
            await Assert.ThrowsAsync<IOException>(() => Orders(worker).ConfirmAsync(request, true, Ct));
        }
        Assert.Equal(LoyaltyCouponStatus.Available, (await ReadCoupon(coupon.CouponId)).Status);
        Assert.False(await db.Set<LoyaltyLedgerEntry>().AnyAsync(x => x.OrderId == quote.OrderId, Ct));
        var pending = await Store(db).GetWalletAsync(new(member.ActorId), Ct);
        Assert.Equal(0, Assert.Single(pending.Cards).Progress);
        Assert.Equal("Reserved", Assert.Single(pending.Coupons).Status);
        var result = await Orders(db).ConfirmAsync(request, true, Ct);
        Assert.Equal("Committed", result.State);
        Assert.Equal(coupon.CouponId, result.RedeemedCouponId);
        Assert.Single(result.IssuedCoupons);
        Assert.Equal(1, result.CardAfter!.Progress);
    }
}
