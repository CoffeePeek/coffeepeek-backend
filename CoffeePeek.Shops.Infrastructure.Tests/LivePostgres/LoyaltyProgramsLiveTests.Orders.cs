using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Loyalty;
using CoffeePeek.Shops.Persistance.Menu;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

public sealed partial class LoyaltyProgramsLiveTests
{
    private LoyaltyOrderStore Orders(ShopsDbContext db) => new(db, Store(db), Qr(db), new LoyaltyDrinkEligibility(db), new(), clock);

    private async Task<LoyaltyQuoteInput> Basket(ShopsDbContext db, SetupData s, IssueLoyaltyPresentationCommand issue,
        int quantity, bool gift = false)
    {
        var qr = await Qr(db).IssueAsync(issue with { RequestId = Guid.NewGuid() }, Ct);
        var line = new LoyaltyBasketLine(Guid.NewGuid(), s.Seed.Drink, quantity);
        return new(s.Seed.Owner, Guid.NewGuid(), Guid.NewGuid(), qr.Token, s.Business.PointIds.Single(), [line], gift ? line.LineId : null);
    }

    private static LoyaltyOrderDecision Decision(LoyaltyQuoteInput basket, LoyaltyQuote quote) =>
        new(basket.ActorId, Guid.NewGuid(), quote.OrderId, quote.QuoteId, quote.QuoteRevision);

    private async Task PayFive(ShopsDbContext db, SetupData s, IssueLoyaltyPresentationCommand issue)
    {
        var input = await Basket(db, s, issue, 5);
        var store = Orders(db);
        var decision = Decision(input, await store.QuoteAsync(input, Ct));
        var paid = await store.ConfirmAsync(decision, true, Ct);
        Assert.Equal(5, paid.CardAfter!.Progress);
    }

    [Fact]
    public async Task OrderQuoteBindsOneQrAndOnlyReservesUntilPaymentIsConfirmed()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var issue = await JoinForQr(s, db);
        var input = await Basket(db, s, issue, 4);
        var store = Orders(db);
        var quote = await store.QuoteAsync(input, Ct);
        Assert.Equal(clock.Now.AddMinutes(5), quote.ExpiresAt);
        Assert.Equal(4, quote.Plan.CardAfter.Progress);
        var row = await db.Set<LoyaltyPresentation>().AsNoTracking().SingleAsync(x => x.MembershipId == issue.MembershipId, Ct);
        Assert.Equal(quote.OrderId, row.OrderId);
        Assert.DoesNotContain(input.PresentationToken, input.ToString());
        var json = await db.Set<LoyaltyOrderSnapshot>().Where(x => x.OrderId == quote.OrderId).Select(x => x.PayloadJson).SingleAsync(Ct);
        Assert.DoesNotContain(input.PresentationToken, json);
        Assert.Equal(0, await db.Set<LoyaltyMembership>().Where(x => x.Id == issue.MembershipId).Select(x => x.Progress).SingleAsync(Ct));
        Assert.False(await db.Set<LoyaltyLedgerEntry>().AnyAsync(x => x.OrderId == quote.OrderId, Ct));
        var decision = Decision(input, quote);
        await Assert.ThrowsAsync<ValidationException>(() => store.ConfirmAsync(decision, false, Ct));
        await Assert.ThrowsAsync<ConflictException>(() => store.ConfirmAsync(decision with { QuoteRevision = 2 }, true, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => store.ConfirmAsync(decision with { ActorId = issue.ActorId }, true, Ct));
        var changed = input with { Lines = [input.Lines[0] with { Quantity = 5 }] };
        await Assert.ThrowsAsync<ConflictException>(() => store.QuoteAsync(changed, Ct));
        await Assert.ThrowsAsync<ConflictException>(() => store.QuoteAsync(changed with { RequestId = Guid.NewGuid() }, Ct));
        await Assert.ThrowsAsync<ValidationException>(() => store.QuoteAsync(input with { RequestId = Guid.NewGuid(), ClientOrderId = Guid.NewGuid() }, Ct));
        var busy = await Assert.ThrowsAsync<ConflictException>(() => Basket(db, s, issue, 2));
        Assert.Equal("ORDER_BUSY", busy.ErrorCode);
        clock.Now = clock.Now.AddMinutes(2);
        Assert.Equal(quote.QuoteId, (await store.QuoteAsync(input, Ct)).QuoteId);
        Assert.Equal(quote.OrderId, (await store.QuoteAsync(input with { RequestId = Guid.NewGuid() }, Ct)).OrderId);
        var committed = await store.ConfirmAsync(decision, true, Ct);
        Assert.Equal("Committed", committed.State);
        Assert.Equal(4, committed.CardAfter!.Progress);
        Assert.Equal("Committed", (await store.CancelAsync(decision with { RequestId = Guid.NewGuid() }, Ct)).State);
        Assert.Equal("Committed", (await Qr(db).OutcomeAsync(new(issue.ActorId, quote.OrderId, false), Ct)).State);
    }

    [Fact]
    public async Task OrderConcurrentRetryCannotDoubleIssueAndGiftNeverEarnsAStamp()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var issue = await JoinForQr(s, db);
        await PayFive(db, s, issue);
        var input = await Basket(db, s, issue, 8, true);
        async Task<LoyaltyQuote> Quote()
        {
            await using var worker = fixture.Context(false);
            return await Orders(worker).QuoteAsync(input, Ct);
        }
        var quotes = await Task.WhenAll(Quote(), Quote());
        Assert.Equal(quotes[0].QuoteId, quotes[1].QuoteId);
        var decision = Decision(input, quotes[0]);
        Assert.False(await db.Set<LoyaltyCoupon>().AnyAsync(x => x.MembershipId == issue.MembershipId, Ct));
        async Task<LoyaltyOrderOutcomeDto> Pay(LoyaltyOrderDecision request)
        {
            await using var worker = fixture.Context(false);
            return await Orders(worker).ConfirmAsync(request, true, Ct);
        }
        var results = await Task.WhenAll(Pay(decision), Pay(decision), Pay(decision with { RequestId = Guid.NewGuid() }));
        foreach (var receipt in results)
        {
            Assert.Equal("Committed", receipt.State);
            Assert.Equal(0, receipt.CardAfter!.Progress);
            Assert.Equal(2, receipt.IssuedCoupons.Length);
            Assert.Contains(receipt.RedeemedCouponId!.Value, receipt.IssuedCoupons);
            Assert.Equal(results[0].LedgerOperationIds, receipt.LedgerOperationIds);
        }
        var coupons = await db.Set<LoyaltyCoupon>().AsNoTracking().Where(x => x.SourceOrderId == decision.OrderId).ToArrayAsync(Ct);
        Assert.Equal(2, coupons.Length);
        Assert.Single(coupons, x => x.Status == LoyaltyCouponStatus.Used);
        var available = Assert.Single(coupons, x => x.Status == LoyaltyCouponStatus.Available);
        Assert.Equal(clock.Now.AddDays(90), available.ExpiresAtUtc);
        var entries = await db.Set<LoyaltyLedgerEntry>().Where(x => x.OrderId == decision.OrderId).ToArrayAsync(Ct);
        Assert.Equal(7, Assert.Single(entries, x => x.Kind == LoyaltyLedgerKind.StampCredit).StampDelta);
        Assert.Equal(-5, entries.Sum(x => x.StampDelta));
        Assert.Single(entries, x => x.Kind == LoyaltyLedgerKind.CouponRedeemed);
        clock.Now = clock.Now.AddHours(1);
        Assert.Equal(results[0].LedgerOperationIds, (await Pay(decision)).LedgerOperationIds);
        var redeem = issue with { RequestId = Guid.NewGuid(), Purpose = "Redeem", CouponId = available.Id };
        var token = await Qr(db).IssueAsync(redeem, Ct);
        var resolved = await Qr(db).ResolveAsync(new(input.ActorId, token.Token, input.PointId), Ct);
        Assert.Equal(available.Id, Assert.Single(resolved.EligibleCoupons).CouponId);
        await Assert.ThrowsAsync<ValidationException>(() => Orders(db).QuoteAsync(input with
            { PresentationToken = token.Token, RequestId = Guid.NewGuid(), ClientOrderId = Guid.NewGuid() }, Ct));
    }

    [Theory]
    [InlineData(true, 8, 2)]
    [InlineData(false, 6, 2)]
    public async Task OrderVersionBoundaryUsesOriginalGiftThenNextThresholdAndFreezesPublishedQuote(bool publishBefore, int threshold, int progress)
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var issue = await JoinForQr(s, db);
        await PayFive(db, s, issue);
        var store = Store(db);
        async Task Publish()
        {
            var next = s.Program.Draft with { Threshold = 8, RewardValidityDays = 30 };
            var draft = await store.SaveDraftAsync(new(s.Seed.Owner, s.Business.BusinessId, s.Program.ProgramId, Guid.NewGuid(), s.Program.Revision, next), Ct);
            await store.PublishProgramAsync(new(s.Seed.Owner, s.Business.BusinessId, s.Program.ProgramId, Guid.NewGuid(), draft.Revision), Ct);
        }
        if (publishBefore) await Publish();
        var input = await Basket(db, s, issue, 3);
        var quote = await Orders(db).QuoteAsync(input, Ct);
        if (!publishBefore) await Publish();
        var paid = await Orders(db).ConfirmAsync(Decision(input, quote), true, Ct);
        Assert.Equal(threshold, paid.CardAfter!.Threshold);
        Assert.Equal(progress, paid.CardAfter.Progress);
        var reward = await db.Set<LoyaltyCoupon>().AsNoTracking().SingleAsync(x => x.SourceOrderId == quote.OrderId, Ct);
        Assert.Equal(clock.Now.AddDays(90), reward.ExpiresAtUtc);
        Assert.Equal(quote.RuleSnapshots[0].RuleVersionId, quote.Plan.RewardRulesByCycle[1]);
    }

    [Fact]
    public async Task OrderExpiryReleasesCardAndLatePaidConfirmCreatesOneReviewWithoutCredit()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var issue = await JoinForQr(s, db);
        var input = await Basket(db, s, issue, 6);
        var store = Orders(db);
        var quote = await store.QuoteAsync(input, Ct);
        var decision = Decision(input, quote);
        clock.Now = quote.ExpiresAt;
        await Assert.ThrowsAsync<ConflictException>(() => store.QuoteAsync(input, Ct));
        var next = await Basket(db, s, issue, 2);
        var second = await store.QuoteAsync(next, Ct);
        var firstReview = await store.ConfirmAsync(decision, true, Ct);
        Assert.Equal("ReviewRequired", firstReview.State);
        Assert.NotNull(firstReview.ReviewId);
        Assert.Equal(firstReview.ReviewId, (await store.ConfirmAsync(decision with { RequestId = Guid.NewGuid() }, true, Ct)).ReviewId);
        Assert.False(await db.Set<LoyaltyLedgerEntry>().AnyAsync(x => x.MembershipId == issue.MembershipId, Ct));
        Assert.Equal("Cancelled", (await store.CancelAsync(Decision(next, second), Ct)).State);
        Assert.False(await db.Set<LoyaltyOrder>().AnyAsync(x => x.MembershipId == issue.MembershipId && x.State == LoyaltyOrderState.Reserved, Ct));
    }

    [Fact]
    public async Task OrderRevokedActorCannotReadReceiptsOrCommitAndPausedProgramNeedsReview()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var issue = await JoinForQr(s, db);
        var staff = Guid.NewGuid();
        var access = Access(db);
        var invite = await access.InviteAsync(new(s.Seed.Owner, s.Business.BusinessId, Guid.NewGuid(), staff, s.Business.PointIds, clock.Now.AddHours(1)), Ct);
        var grant = await access.AcceptAsync(new(staff, s.Business.BusinessId, invite.InvitationId, Guid.NewGuid(), invite.OneTimeToken!), Ct);
        var input = (await Basket(db, s, issue, 6)) with { ActorId = staff };
        var store = Orders(db);
        var quote = await store.QuoteAsync(input, Ct);
        await access.RevokeAsync(new(s.Seed.Owner, s.Business.BusinessId, grant.GrantId, Guid.NewGuid(), grant.Revision), Ct);
        await Assert.ThrowsAsync<ForbiddenException>(() => store.QuoteAsync(input, Ct));
        await Assert.ThrowsAsync<ForbiddenException>(() => store.ConfirmAsync(Decision(input, quote), true, Ct));
        Assert.False(await db.Set<LoyaltyReviewCase>().AnyAsync(x => x.OrderId == quote.OrderId, Ct));
        clock.Now = quote.ExpiresAt;
        var next = await Basket(db, s, issue, 6);
        var second = await store.QuoteAsync(next, Ct);
        await Store(db).PauseProgramAsync(new(s.Seed.Owner, s.Business.BusinessId, s.Program.ProgramId, Guid.NewGuid(), s.Program.Revision, true), Ct);
        await Assert.ThrowsAsync<ConflictException>(() => store.QuoteAsync(next, Ct));
        Assert.Equal("ReviewRequired", (await store.ConfirmAsync(Decision(next, second), true, Ct)).State);
        Assert.False(await db.Set<LoyaltyCoupon>().AnyAsync(x => x.MembershipId == issue.MembershipId, Ct));
    }

    [Fact]
    public async Task OrderFailureSavingFinalReceiptRollsBackJournalCardAndGiftThenRetrySucceedsExactlyOnce()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var issue = await JoinForQr(s, db);
        var input = await Basket(db, s, issue, 7, true);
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
        Assert.Equal("Reserved", (await Qr(db).OutcomeAsync(new(issue.ActorId, quote.OrderId, false), Ct)).State);
        Assert.False(await db.Set<LoyaltyLedgerEntry>().AnyAsync(x => x.OrderId == quote.OrderId, Ct));
        Assert.False(await db.Set<LoyaltyCoupon>().AnyAsync(x => x.SourceOrderId == quote.OrderId, Ct));
        Assert.Equal(0L, await db.Set<LoyaltyMembership>().Where(x => x.Id == issue.MembershipId).Select(x => x.Revision).SingleAsync(Ct));
        var paid = await Orders(db).ConfirmAsync(request, true, Ct);
        Assert.Equal(Assert.Single(paid.IssuedCoupons), paid.RedeemedCouponId);
        Assert.Equal(paid.LedgerOperationIds, (await Orders(db).ConfirmAsync(request, true, Ct)).LedgerOperationIds);
    }

    [Fact]
    public async Task OrderDifferentClientIdentitiesCompeteForOnePresentationAndOneReservation()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var issue = await JoinForQr(s, db);
        var input = await Basket(db, s, issue, 1);
        async Task<Guid?> TryQuote()
        {
            await using var worker = fixture.Context(false);
            try
            {
                var quote = await Orders(worker).QuoteAsync(input with
                    { RequestId = Guid.NewGuid(), ClientOrderId = Guid.NewGuid() }, Ct);
                return quote.OrderId;
            }
            catch (ValidationException e) when (e.ErrorCode == "INVALID_PRESENTATION") { return null; }
        }
        var winner = Assert.Single(await Task.WhenAll(TryQuote(), TryQuote()), x => x.HasValue);
        Assert.Equal(winner, await db.Set<LoyaltyOrder>().Where(x => x.MembershipId == issue.MembershipId).Select(x => x.Id).SingleAsync(Ct));
        Assert.Equal(winner, await db.Set<LoyaltyPresentation>().Where(x => x.MembershipId == issue.MembershipId).Select(x => x.OrderId).SingleAsync(Ct));
        Assert.False(await db.Set<LoyaltyLedgerEntry>().AnyAsync(x => x.MembershipId == issue.MembershipId, Ct));
    }
}
