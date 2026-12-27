using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Ownership;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

public sealed partial class LoyaltyProgramsLiveTests
{
    private Task<LoyaltyPage<LoyaltyJournalItem>> Journal(SetupData s, Guid? guest = null, string? cursor = null, int limit = 50) =>
        Visit(x => x.JournalAsync(new(s.Seed.Owner, s.Seed.Shop.Id, guest, cursor, limit), Ct));
    private Task<LoyaltyJournalItem> Cancel(SetupData s, Guid visit, string reason = "Ошибка", Guid? actor = null) =>
        Visit(x => x.CancelStampAsync(new(actor ?? s.Seed.Owner, s.Seed.Shop.Id, visit, reason), Ct));
    private Task<LoyaltyJournalSummary> Summary(SetupData s, DateTime from, DateTime to) =>
        Visit(x => x.SummaryAsync(new(s.Seed.Owner, s.Seed.Shop.Id, from, to), Ct));

    private async Task<LoyaltyVisitDto> PhoneDrink(SetupData s, Guid guest)
    {
        var token = (await Scan(s, guest, await Phone(s))).VisitToken!;
        var result = await Confirm(new(guest, Guid.NewGuid(), s.Seed.Shop.Id, s.Seed.Drink, token));
        clock.Now = result.NextVisitAtUtc!.Value;
        return result;
    }

    [Fact]
    public async Task JournalShowsEveryDrinkNewestFirstByPageAndByGuest()
    {
        var s = await Setup(); Guid guest = Guid.NewGuid(), friend = Guid.NewGuid();
        var first = await Drink(s, guest); var second = await PhoneDrink(s, guest); var third = await Drink(s, friend);

        var page = await Journal(s, limit: 2);
        Assert.Equal([third.VisitId, second.VisitId], page.Items.Select(x => x.VisitId));
        var last = await Journal(s, cursor: page.NextCursor, limit: 2);
        var item = Assert.Single(last.Items);
        Assert.Null(last.NextCursor);
        Assert.Equal((first.VisitId, first.CreatedAtUtc, LoyaltyQrKind.Printed, LoyaltyVisitResult.Stamp, true),
            (item.VisitId, item.CreatedAtUtc, item.Qr, item.Result, item.CanCancel));
        Assert.Equal(s.Seed.Drink, item.Drink.DrinkId);
        Assert.NotEmpty(item.Drink.NameRu);
        Assert.Equal(LoyaltyQrKind.Phone, page.Items[1].Qr);
        Assert.DoesNotContain(guest, page.Items.Concat(last.Items).Select(x => x.GuestId));

        Assert.Equal([second.VisitId, first.VisitId], (await Journal(s, item.GuestId)).Items.Select(x => x.VisitId));
        await Fails<ValidationException>("INVALID_CURSOR", () => Journal(s, item.GuestId, page.NextCursor));
        await Fails<ValidationException>("INVALID_REQUEST", () => Journal(s, limit: 101));
    }

    [Fact]
    public async Task CancellingTakesOneStampOnceAndKeepsTheRecord()
    {
        var s = await Setup(); var guest = Guid.NewGuid();
        var kept = await Drink(s, guest); var wrong = await Confirm(await Scanned(s, guest));
        var results = await Task.WhenAll(Cancel(s, wrong.VisitId, " Не тот гость "), Cancel(s, wrong.VisitId, " Не тот гость "));
        Assert.Equal(results[0], results[1]);
        Assert.Equal(("Не тот гость", false), (results[0].Cancellation!.Reason, results[0].CanCancel));
        clock.Now = clock.Now.AddMinutes(1);
        Assert.Equal(results[0], await Cancel(s, wrong.VisitId, "Другая причина"));

        Assert.Equal(1, (await Scan(s, guest, null)).Stamps);
        await AssertLedgerMatchesCard(guest);
        var journal = (await Journal(s)).Items;
        Assert.Equal(results[0], journal.Single(x => x.VisitId == wrong.VisitId));
        Assert.True(journal.Single(x => x.VisitId == kept.VisitId).CanCancel);
        // The cancelled drink still holds the limit, so the guest cannot simply stamp again.
        Assert.Equal(LoyaltyVisitStatus.LimitActive, (await Scan(s, guest, await Printed(s))).Status);
        await Fails<ValidationException>("INVALID_REQUEST", () => Cancel(s, kept.VisitId, "  "));
    }

    [Fact]
    public async Task CancellingAStampOfAFullCardPutsTheGiftOff()
    {
        var s = await Setup(); var guest = Guid.NewGuid(); LoyaltyVisitDto visit = null!;
        for (var stamp = 0; stamp < 6; stamp++) visit = await Drink(s, guest);
        Assert.True(visit.BenefitReady);
        await Cancel(s, visit.VisitId);
        var scan = await Scan(s, guest, null);
        Assert.Equal((5, LoyaltyVisitResult.Stamp), (scan.Stamps, scan.NextResult));
    }

    [Fact]
    public async Task SpentStampsAndGiftsAreRefusedInsteadOfTakingAnotherStamp()
    {
        var s = await Setup(); s = await Republish(s, x => x with { Threshold = 1 }); var guest = Guid.NewGuid();
        var spent = await Drink(s, guest); var gift = await Drink(s, guest); var current = await Drink(s, guest);
        Assert.Equal(LoyaltyVisitResult.Benefit, gift.Result);
        await Fails<ConflictException>("STAMP_SPENT", () => Cancel(s, spent.VisitId));
        await Fails<ConflictException>("NOT_A_STAMP", () => Cancel(s, gift.VisitId));
        Assert.Equal([true, false, false], (await Journal(s)).Items.Select(x => x.CanCancel));
        await Cancel(s, current.VisitId);
        Assert.Equal(0, (await Scan(s, guest, null)).Stamps);
        await AssertLedgerMatchesCard(guest);
    }

    [Fact]
    public async Task ExpiredStampsCannotBeCancelledAndACancelledStampDoesNotProlongTheRest()
    {
        var s = await Setup(); s = await Republish(s, x => x with { StampValidityDays = 10 }); Guid guest = Guid.NewGuid(), other = Guid.NewGuid();
        var old = await Drink(s, guest); await Drink(s, other);
        clock.Now = clock.Now.AddDays(9);
        await Cancel(s, (await Drink(s, other)).VisitId);
        clock.Now = clock.Now.AddDays(2);
        Assert.Equal(0, (await Scan(s, other, null)).Stamps);
        var fresh = await Drink(s, guest);
        Assert.Equal(1, fresh.Stamps);
        await Fails<ConflictException>("STAMP_SPENT", () => Cancel(s, old.VisitId));
        await Cancel(s, fresh.VisitId);
        await AssertLedgerMatchesCard(guest);
    }

    [Fact]
    public async Task ExpiredStampCannotBeCancelledEvenBeforeTheNextDrink()
    {
        var s = await Setup(); s = await Republish(s, x => x with { StampValidityDays = 10 }); Guid guest = Guid.NewGuid(), other = Guid.NewGuid();
        var stamp = await Drink(s, guest);
        // The started round keeps its own term, whatever the owner publishes later.
        s = await Republish(s, x => x with { StampValidityDays = 90 });
        var fresh = await Drink(s, other);
        async Task<int> Entries() { await using var db = fixture.Context(false); return await db.Set<LoyaltyLedgerEntry>().CountAsync(x => x.BusinessId == s.Business.BusinessId, Ct); }
        async Task<bool> CanCancel(Guid visit) => (await Journal(s)).Items.Single(x => x.VisitId == visit).CanCancel;

        clock.Now = stamp.CreatedAtUtc.AddDays(10).AddSeconds(-1);
        Assert.True(await CanCancel(stamp.VisitId));
        var before = await Entries();
        foreach (var moment in new[] { stamp.CreatedAtUtc.AddDays(10), stamp.CreatedAtUtc.AddDays(11) })
        {
            clock.Now = moment;
            Assert.Equal(0, (await Scan(s, guest, null)).Stamps);
            Assert.False(await CanCancel(stamp.VisitId));
            Assert.True(await CanCancel(fresh.VisitId));
            await Fails<ConflictException>("STAMP_SPENT", () => Cancel(s, stamp.VisitId));
            Assert.Equal(before, await Entries());
        }
        await AssertLedgerMatchesCard(guest);
    }

    [Fact]
    public async Task ExpiredStampsAreGoneInTheWalletAndCannotEarnAGiftAtTheRegister()
    {
        var s = await Setup(); s = await Republish(s, x => x with { StampValidityDays = 10 }); var guest = Guid.NewGuid(); LoyaltyVisitDto last = null!;
        for (var stamp = 0; stamp < 5; stamp++) last = await Drink(s, guest);
        await using var db = fixture.Context(false);
        async Task<LoyaltyCardDto> Card() => Assert.Single((await Store(db).GetWalletAsync(new(guest, null, 20), Ct)).Cards);
        var qr = new IssueLoyaltyPresentationCommand(guest, Guid.NewGuid(), (await Card()).MembershipId, "Accrual", null);

        clock.Now = last.CreatedAtUtc.AddDays(10).AddSeconds(-30);
        var coupon = await Claim(db, s, qr);
        Assert.Equal((5, 5), ((await Scan(s, guest, null)).Stamps, (await Card()).Progress));
        var live = await Basket(db, s, qr, 1);
        var quote = (await LoyaltyOrderHandler.Handle(live, Orders(db), Ct)).Data;
        Assert.Equal((5, 0), (quote.StampsBefore, quote.StampsAfter));
        Assert.Equal(1, Assert.Single(quote.IssuedRewardPreview).Count);
        await LoyaltyOrderHandler.Handle(new CancelLoyaltyOrderCommand(live.ActorId, Guid.NewGuid(), quote.OrderId, quote.QuoteRevision), Orders(db), Ct);
        var shownBefore = await Basket(db, s, qr, 1);

        clock.Now = last.CreatedAtUtc.AddDays(10);
        Assert.Equal((0, 0), ((await Scan(s, guest, null)).Stamps, (await Card()).Progress));
        // Neither a QR shown a moment earlier nor a new one lets the register use the expired stamps.
        await Fails<ConflictException>("GUEST_SCAN_REQUIRED", () => LoyaltyOrderHandler.Handle(shownBefore, Orders(db), Ct));
        await Fails<ConflictException>("GUEST_SCAN_REQUIRED", () => Basket(db, s, qr, 1));
        // A coupon the guest already owns does not expire with the stamps and brings no new ones.
        var redeem = await RedeemBasket(db, s, qr, coupon.CouponId, 2);
        var paid = (await LoyaltyOrderHandler.Handle(redeem, Orders(db), Ct)).Data;
        Assert.Equal((0, 0), (paid.StampsBefore, paid.StampsAfter));
        var done = await LoyaltyOrderHandler.Handle(new ConfirmLoyaltyOrderCommand(redeem.ActorId, Guid.NewGuid(), paid.OrderId, paid.QuoteId, paid.QuoteRevision, true), Orders(db), Ct);
        Assert.Equal("Committed", done.Data.State);
        await AssertLedgerMatchesCard(guest);

        Assert.Equal(1, (await Drink(s, guest)).Stamps);
        Assert.Equal(1, (await Card()).Progress);
        await AssertLedgerMatchesCard(guest);
    }

    [Fact]
    public async Task SummaryCountsThePeriodWithoutCancelledStamps()
    {
        var s = await Setup(); s = await Republish(s, x => x with { Threshold = 1 }); Guid guest = Guid.NewGuid(), friend = Guid.NewGuid();
        var from = clock.Now;
        await Drink(s, guest); await Drink(s, guest);
        var wrong = await Drink(s, friend); await Cancel(s, wrong.VisitId);
        var to = clock.Now;
        await Drink(s, friend);
        var total = await Summary(s, from, to);
        Assert.Equal((1, 1, 1, 1), (total.Stamps, total.Benefits, total.Guests, total.CancelledStamps));
        Assert.Empty(total.FlaggedGuests);
        Assert.Equal(2, (await Summary(s, from, to.AddSeconds(1))).Guests);
        await Fails<ValidationException>("INVALID_REQUEST", () => Summary(s, to, from));
        await Fails<ValidationException>("INVALID_REQUEST", () => Summary(s, from, from.AddDays(367)));
    }

    [Fact]
    public async Task FlagsGuestsWhoOftenComeBackTooEarly()
    {
        var s = await Setup(); Guid guest = Guid.NewGuid(), calm = Guid.NewGuid(); var from = clock.Now;
        for (var day = 0; day < 3; day++)
        {
            await Confirm(await Scanned(s, guest)); await Confirm(await Scanned(s, calm));
            // Checking progress without a QR or with a stale one is not an attempt.
            await Scan(s, calm, null);
            clock.Now = clock.Now.AddMinutes(10);
            await Scan(s, guest, await Printed(s)); await Scan(s, guest, await Printed(s));
            clock.Now = clock.Now.AddDays(1);
        }
        var flagged = Assert.Single((await Summary(s, from, clock.Now)).FlaggedGuests);
        Assert.Equal((3, 3, true, false), (flagged.Visits, flagged.RepeatAttempts, flagged.OftenAtLimit, flagged.PrintedQrOnly));
        var visits = (await Journal(s, flagged.GuestId)).Items;
        Assert.Equal(3, visits.Length);
        Assert.All(visits, x => Assert.Equal(x.CreatedAtUtc.AddMinutes(10), x.RepeatAttemptAtUtc));
        Assert.Equal(3, (await Scan(s, guest, null)).Stamps);
    }

    [Fact]
    public async Task ScanOfASwitchedOffPrintedQr_IsNotAnEarlyReturn()
    {
        var s = await Setup(); var guest = Guid.NewGuid(); var printed = await Printed(s); var from = clock.Now;
        s = await Republish(s, x => x with { PrintedQrStamps = false });
        for (var day = 0; day < 3; day++)
        {
            await Confirm(new(guest, Guid.NewGuid(), s.Seed.Shop.Id, s.Seed.Drink, (await Scan(s, guest, await Phone(s))).VisitToken!));
            Assert.Equal(LoyaltyVisitStatus.LimitActive, (await Scan(s, guest, printed)).Status);
            clock.Now = clock.Now.AddDays(1);
        }
        Assert.Empty((await Summary(s, from, clock.Now)).FlaggedGuests);
        Assert.All((await Journal(s)).Items, x => Assert.Null(x.RepeatAttemptAtUtc));
    }

    [Fact]
    public async Task PrintedOnlyGuestsStandOutOnlyWhereThePhoneQrIsUsed()
    {
        var s = await Setup(); Guid guest = Guid.NewGuid(), regular = Guid.NewGuid(); var from = clock.Now;
        for (var visit = 0; visit < 5; visit++) await Drink(s, guest);
        Assert.Empty((await Summary(s, from, clock.Now)).FlaggedGuests);
        await PhoneDrink(s, regular);
        var flagged = Assert.Single((await Summary(s, from, clock.Now)).FlaggedGuests);
        Assert.Equal((5, false, true), (flagged.Visits, flagged.OftenAtLimit, flagged.PrintedQrOnly));
    }

    [Fact]
    public async Task OnlyTheCurrentOwnerSeesAndChangesTheirCafe()
    {
        var s = await Setup(); var other = await Setup(); Guid guest = Guid.NewGuid(), staff = Guid.NewGuid();
        var visit = await Drink(s, guest);
        foreach (var stranger in new[] { guest, staff, other.Seed.Owner })
        {
            await Fails<NotFoundException>("RESOURCE_NOT_FOUND", () => Cancel(s, visit.VisitId, actor: stranger));
            await Fails<NotFoundException>("RESOURCE_NOT_FOUND", () => Visit(x => x.JournalAsync(new(stranger, s.Seed.Shop.Id), Ct)));
            await Fails<NotFoundException>("RESOURCE_NOT_FOUND", () => Visit(x => x.SummaryAsync(new(stranger, s.Seed.Shop.Id, clock.Now.AddDays(-1), clock.Now), Ct)));
        }
        await Fails<NotFoundException>("RESOURCE_NOT_FOUND", () => Cancel(other, visit.VisitId));
        Assert.Empty((await Journal(other)).Items);
        Assert.Empty((await Journal(other, (await Journal(s)).Items[0].GuestId)).Items);
        Assert.Equal(1, (await Scan(s, guest, null)).Stamps);
    }
}
