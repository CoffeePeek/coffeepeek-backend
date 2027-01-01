using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;
using CoffeePeek.Shops.Infrastructure.Loyalty;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Loyalty;
using CoffeePeek.Shops.Persistance.Ownership;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

public sealed partial class LoyaltyProgramsLiveTests
{
    private readonly LoyaltyVisitCodes visitCodes = new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Loyalty:PresentationKey"] = Convert.ToBase64String(new byte[32]) }).Build(), Options.Create(new AttributionOptions()));

    private LoyaltyVisitStore Visits(ShopsDbContext db) =>
        new(db, Store(db), new LoyaltyShopAccess(db), new LoyaltyShopDirectory(db), Access(db), visitCodes, pages, clock);

    private async Task<T> Visit<T>(Func<LoyaltyVisitStore, Task<T>> action)
    {
        await using var db = fixture.Context(false);
        return await action(Visits(db));
    }

    private static string Code(LoyaltyShopQrDto qr) => qr.Url[(qr.Url.IndexOf("&qr=", StringComparison.Ordinal) + 4)..];
    private async Task<string> Printed(SetupData s) => Code(await Visit(x => x.PrintedQrAsync(new(s.Seed.Owner, s.Seed.Shop.Id), Ct)));
    private async Task<string> Phone(SetupData s, Guid? staff = null) => Code(await Visit(x => x.PhoneQrAsync(new(staff ?? s.Seed.Owner, s.Seed.Shop.Id), Ct)));
    private Task<LoyaltyVisitPreviewDto> Scan(SetupData s, Guid guest, string? code) => Visit(x => x.ScanAsync(new(guest, s.Seed.Shop.PublicSlug!, code), Ct));
    private Task<LoyaltyVisitDto> Confirm(ConfirmLoyaltyVisitCommand command) => Visit(x => x.ConfirmAsync(command, Ct));

    private async Task<ConfirmLoyaltyVisitCommand> Scanned(SetupData s, Guid guest, Guid? drink = null) =>
        new(guest, Guid.NewGuid(), s.Seed.Shop.Id, drink ?? s.Seed.Drink, (await Scan(s, guest, await Printed(s))).VisitToken!);

    /// <summary>Scan and confirm, then wait until the café accepts the next drink.</summary>
    private async Task<LoyaltyVisitDto> Drink(SetupData s, Guid guest, Guid? drink = null)
    {
        var result = await Confirm(await Scanned(s, guest, drink));
        clock.Now = result.NextVisitAtUtc ?? clock.Now;
        return result;
    }

    private async Task<SetupData> Republish(SetupData s, Func<LoyaltyRuleInput, LoyaltyRuleInput> change)
    {
        await using var db = fixture.Context(false); var store = Store(db);
        var draft = await store.SaveDraftAsync(new(s.Seed.Owner, s.Business.BusinessId, s.Program.ProgramId, Guid.NewGuid(), s.Program.Revision, change(s.Program.Draft)), Ct);
        return s with { Program = await store.PublishProgramAsync(new(s.Seed.Owner, s.Business.BusinessId, s.Program.ProgramId, Guid.NewGuid(), draft.Revision), Ct) };
    }

    private async Task<SetupData> Pause(SetupData s, bool pause)
    {
        await using var db = fixture.Context(false);
        return s with { Program = await Store(db).PauseProgramAsync(new(s.Seed.Owner, s.Business.BusinessId, s.Program.ProgramId, Guid.NewGuid(), s.Program.Revision, pause), Ct) };
    }

    private async Task<Guid> AddDrink()
    {
        await using var db = fixture.Context(false);
        var id = Guid.NewGuid();
        db.Add(CoffeeDrinkDefinition.CreateWithId(id, "loyalty-" + id.ToString("N"), "Капучино", "Cappuccino", CoffeeDrinkCategory.Espresso, "", 2));
        await db.SaveChangesAsync(Ct);
        return id;
    }

    private static async Task Fails<T>(string code, Func<Task> action) where T : BaseException =>
        Assert.Equal(code, (await Assert.ThrowsAsync<T>(action)).ErrorCode);

    /// <summary>Of two parallel requests either one may win, so a test asks which did and never assumes the order.</summary>
    private async Task<bool> Won(ConfirmLoyaltyVisitCommand command)
    {
        try { await Confirm(command); return true; }
        catch (ConflictException e) when (e.ErrorCode == "STAMP_LIMIT") { return false; }
    }

    private async Task AssertLedgerMatchesCard(Guid guest)
    {
        await using var db = fixture.Context(false);
        var card = await db.Set<LoyaltyMembership>().AsNoTracking().SingleAsync(x => x.UserId == guest, Ct);
        Assert.Equal(card.Progress, await db.Set<LoyaltyLedgerEntry>().Where(x => x.MembershipId == card.Id).SumAsync(x => x.StampDelta, Ct));
    }

    [Fact]
    public async Task GuestCollectsSixStampsTakesTheSeventhFreeAndStartsAgainWithoutJoining()
    {
        var s = await Setup(); var guest = Guid.NewGuid();
        var first = await Scan(s, guest, await Printed(s));
        Assert.Equal((LoyaltyVisitStatus.Ready, 0, 6, LoyaltyVisitResult.Stamp), (first.Status, first.Stamps, first.StampsNeeded, first.NextResult));
        Assert.Equal(s.Seed.Drink, Assert.Single(first.Drinks).DrinkId);
        Assert.Equal(s.Seed.Drink, first.SuggestedDrinkId);
        await using (var db = fixture.Context(false))
            Assert.False(await db.Set<LoyaltyMembership>().AnyAsync(x => x.UserId == guest, Ct));

        for (var stamp = 1; stamp <= 6; stamp++)
        {
            var visit = await Drink(s, guest);
            Assert.Equal((LoyaltyVisitResult.Stamp, stamp, stamp == 6), (visit.Result, visit.Stamps, visit.BenefitReady));
        }
        Assert.Equal((6, LoyaltyVisitResult.Benefit), Next(await Scan(s, guest, null)));
        var gift = await Drink(s, guest);
        Assert.Equal((LoyaltyVisitResult.Benefit, LoyaltyBenefitKind.FreeDrink, null, 0), (gift.Result, gift.BenefitKind, gift.DiscountPercent, gift.Stamps));
        Assert.Equal((0, LoyaltyVisitResult.Stamp), Next(await Scan(s, guest, null)));
        Assert.Equal(1, (await Drink(s, guest)).Stamps);
        await AssertLedgerMatchesCard(guest);

        static (int, LoyaltyVisitResult) Next(LoyaltyVisitPreviewDto x) => (x.Stamps, x.NextResult);
    }

    [Fact]
    public async Task ReadingNeverCountsAndRetriesOrParallelRequestsGiveOneStamp()
    {
        var s = await Setup(); var guest = Guid.NewGuid();
        var command = await Scanned(s, guest);
        var other = command with { RequestId = Guid.NewGuid() };
        var same = await Task.WhenAll(Confirm(command), Confirm(command));
        Assert.Equal(same[0], same[1]);
        await Fails<ConflictException>("STAMP_LIMIT", () => Confirm(other));
        clock.Now = clock.Now.AddDays(1);
        Assert.Equal(same[0], await Confirm(command));
        await Fails<ConflictException>("IDEMPOTENCY_CONFLICT", () => Confirm(command with { DrinkId = Guid.NewGuid() }));

        var parallel = await Scanned(s, guest);
        var results = await Task.WhenAll(Won(parallel), Won(parallel with { RequestId = Guid.NewGuid() }));
        Assert.Single(results, x => x);
        Assert.Equal(2, (await Scan(s, guest, null)).Stamps);
        await AssertLedgerMatchesCard(guest);
    }

    [Fact]
    public async Task TwoFirstVisitsOfANewGuestCreateOneCard()
    {
        var s = await Setup(); var guest = Guid.NewGuid();
        var command = await Scanned(s, guest);
        Assert.Single(await Task.WhenAll(Won(command), Won(command with { RequestId = Guid.NewGuid() })), x => x);
        await using var db = fixture.Context(false);
        Assert.Equal(1, (await db.Set<LoyaltyMembership>().SingleAsync(x => x.UserId == guest, Ct)).Progress);
    }

    [Fact]
    public async Task LimitIsPerGuestAndFollowsTheOwnersNumberAtOnce()
    {
        var s = await Setup(); Guid guest = Guid.NewGuid(), friend = Guid.NewGuid();
        var visit = await Confirm(await Scanned(s, guest));
        Assert.Equal(clock.Now.AddHours(3), visit.NextVisitAtUtc);
        var limited = await Scan(s, guest, await Printed(s));
        Assert.Equal((LoyaltyVisitStatus.LimitActive, visit.NextVisitAtUtc, null, 1), (limited.Status, limited.NextVisitAtUtc, limited.VisitToken, limited.Stamps));
        Assert.Equal(1, (await Confirm(await Scanned(s, friend))).Stamps);

        clock.Now = clock.Now.AddHours(2);
        Assert.Equal(LoyaltyVisitStatus.LimitActive, (await Scan(s, guest, null)).Status);
        s = await Republish(s, x => x with { StampIntervalHours = 1 });
        Assert.Equal(2, (await Confirm(await Scanned(s, guest))).Stamps);
    }

    [Fact]
    public async Task PhoneQrExpiresButAScannedGuestHasTimeToChooseADrink()
    {
        var s = await Setup(); var guest = Guid.NewGuid();
        var qr = await Visit(x => x.PhoneQrAsync(new(s.Seed.Owner, s.Seed.Shop.Id), Ct));
        Assert.Equal((clock.Now.AddSeconds(60), clock.Now.AddSeconds(90)), (qr.RefreshAtUtc, qr.ExpiresAtUtc));
        Assert.StartsWith($"https://coffeepeek.by/coffee-shops/{s.Seed.Shop.PublicSlug}?checkin=1&qr=", qr.Url);
        clock.Now = clock.Now.AddSeconds(89);
        var scan = await Scan(s, guest, Code(qr));
        Assert.Equal(LoyaltyVisitStatus.Ready, scan.Status);
        clock.Now = clock.Now.AddSeconds(1);
        var late = await Scan(s, guest, Code(qr));
        Assert.Equal((LoyaltyVisitStatus.CodeExpired, null), (late.Status, late.VisitToken));

        var command = new ConfirmLoyaltyVisitCommand(guest, Guid.NewGuid(), s.Seed.Shop.Id, s.Seed.Drink, scan.VisitToken!);
        clock.Now = scan.VisitTokenExpiresAtUtc!.Value;
        await Fails<ConflictException>("QR_EXPIRED", () => Confirm(command));
        clock.Now = clock.Now.AddSeconds(-1);
        await Confirm(command);
        await using var db = fixture.Context(false);
        var row = await db.Set<LoyaltyVisit>().SingleAsync(x => x.PointId == s.Business.PointIds.Single(), Ct);
        Assert.Equal((LoyaltyQrKind.Phone, s.Seed.Owner), (row.Qr, row.ShownByUserId));
    }

    [Fact]
    public async Task ForeignCafeForgedCodeAndForwardedTokenNeverCount()
    {
        var s = await Setup(); var other = await Setup(); Guid guest = Guid.NewGuid(), stranger = Guid.NewGuid();
        await Fails<ValidationException>("INVALID_QR", async () => await Scan(s, guest, await Printed(other)));
        await Fails<ValidationException>("INVALID_QR", async () => await Scan(s, guest, await Phone(other)));
        await Fails<ValidationException>("INVALID_QR", () => Scan(s, guest, "forged"));
        var command = await Scanned(s, guest);
        await Fails<ValidationException>("INVALID_QR", () => Confirm(command with { ActorId = stranger }));
        await Fails<ValidationException>("INVALID_QR", () => Confirm(command with { ShopId = other.Seed.Shop.Id, DrinkId = other.Seed.Drink }));
        var raw = await Printed(s);
        await Fails<ValidationException>("INVALID_QR", () => Confirm(command with { VisitToken = raw }));
        Assert.Equal(LoyaltyVisitStatus.ScanRequired, (await Scan(s, guest, null)).Status);

        await Assert.ThrowsAsync<ForbiddenException>(() => Phone(s, other.Seed.Owner));
        await Assert.ThrowsAsync<NotFoundException>(() => Visit(x => x.PrintedQrAsync(new(other.Seed.Owner, s.Seed.Shop.Id), Ct)));
        await using var db = fixture.Context(false);
        Assert.False(await db.Set<LoyaltyVisit>().AnyAsync(x => x.BusinessId == s.Business.BusinessId || x.BusinessId == other.Business.BusinessId, Ct));
    }

    [Fact]
    public async Task BaristaShowsThePhoneQrAndLosesItImmediatelyAfterRevocation()
    {
        var s = await Setup(); Guid barista = Guid.NewGuid(), guest = Guid.NewGuid(); var point = s.Business.PointIds.Single();
        await using var db = fixture.Context(false); var access = Access(db);
        await Assert.ThrowsAsync<ForbiddenException>(() => Phone(s, barista));
        var invitation = await access.InviteAsync(new(s.Seed.Owner, s.Business.BusinessId, Guid.NewGuid(), barista, [point], clock.Now.AddDays(1)), Ct);
        var grant = await access.AcceptAsync(new(barista, s.Business.BusinessId, invitation.InvitationId, Guid.NewGuid(), invitation.OneTimeToken!), Ct);
        var code = await Phone(s, barista);
        await Assert.ThrowsAsync<NotFoundException>(() => Visit(x => x.PrintedQrAsync(new(barista, s.Seed.Shop.Id), Ct)));
        var token = (await Scan(s, guest, code)).VisitToken!;
        await access.RevokeAsync(new(s.Seed.Owner, s.Business.BusinessId, grant.GrantId, Guid.NewGuid(), grant.Revision), Ct);
        await Fails<ValidationException>("INVALID_QR", () => Scan(s, guest, code));
        await Fails<ValidationException>("INVALID_QR", () => Confirm(new(guest, Guid.NewGuid(), s.Seed.Shop.Id, s.Seed.Drink, token)));
        await Assert.ThrowsAsync<ForbiddenException>(() => Phone(s, barista));
    }

    [Fact]
    public async Task OwnerCanTurnPrintedStampsOffAndPauseWithoutLosingStamps()
    {
        var s = await Setup(); var guest = Guid.NewGuid();
        await Drink(s, guest);
        var scannedBefore = await Scanned(s, guest);
        s = await Republish(s, x => x with { PrintedQrStamps = false });
        Assert.False(s.Program.PublishedRule!.PrintedQrStamps);
        Assert.Equal(LoyaltyVisitStatus.PrintedQrOff, (await Scan(s, guest, await Printed(s))).Status);
        await Fails<ConflictException>("PRINTED_QR_OFF", () => Confirm(scannedBefore));
        Assert.Equal(LoyaltyVisitStatus.Ready, (await Scan(s, guest, await Phone(s))).Status);

        s = await Pause(s, true);
        var paused = await Scan(s, guest, await Phone(s));
        Assert.Equal((LoyaltyVisitStatus.Paused, 1, null), (paused.Status, paused.Stamps, paused.VisitToken));
        await Fails<ConflictException>("PROGRAM_PAUSED", () => Confirm(scannedBefore));
        s = await Pause(s, false);
        var token = (await Scan(s, guest, await Phone(s))).VisitToken!;
        Assert.Equal(2, (await Confirm(new(guest, Guid.NewGuid(), s.Seed.Shop.Id, s.Seed.Drink, token))).Stamps);
    }

    [Fact]
    public async Task StartedRoundKeepsItsTermsAndTheNextOneTakesTheNewTerms()
    {
        var s = await Setup(); var guest = Guid.NewGuid(); var newDrink = await AddDrink();
        s = await Republish(s, x => x with { Threshold = 2 });
        await Drink(s, guest);
        s = await Republish(s, x => x with { Threshold = 4, EligibleDrinkIds = [newDrink], RewardDrinkIds = [newDrink],
            BenefitKind = LoyaltyBenefitKind.DrinkDiscount, DiscountPercent = 30 });
        await Fails<ValidationException>("DRINK_NOT_ELIGIBLE", async () => await Confirm(await Scanned(s, guest, newDrink)));
        Assert.True((await Drink(s, guest)).BenefitReady);
        var gift = await Drink(s, guest);
        Assert.Equal((LoyaltyVisitResult.Benefit, LoyaltyBenefitKind.FreeDrink), (gift.Result, gift.BenefitKind));

        for (var stamp = 1; stamp <= 4; stamp++) Assert.Equal((stamp, 4), Count(await Drink(s, guest, newDrink)));
        var discount = await Drink(s, guest, newDrink);
        Assert.Equal((LoyaltyVisitResult.Benefit, LoyaltyBenefitKind.DrinkDiscount, 30, 0),
            (discount.Result, discount.BenefitKind, discount.DiscountPercent, discount.Stamps));
        Assert.Equal(1, (await Drink(s, guest, newDrink)).Stamps);
        await AssertLedgerMatchesCard(guest);

        static (int, int) Count(LoyaltyVisitDto x) => (x.Stamps, x.StampsNeeded);
    }

    [Fact]
    public async Task OnlySuitableDrinksAreOfferedAndTheLastOneIsSuggested()
    {
        var s = await Setup(); var guest = Guid.NewGuid(); var cappuccino = await AddDrink();
        s = await Republish(s, x => x with { Threshold = 2, EligibleDrinkIds = [s.Seed.Drink, cappuccino], RewardDrinkIds = [s.Seed.Drink] });
        Assert.Null((await Scan(s, guest, null)).SuggestedDrinkId);
        await Fails<ValidationException>("DRINK_NOT_ELIGIBLE", async () => await Confirm(await Scanned(s, guest, Guid.NewGuid())));
        await Drink(s, guest, cappuccino);
        var next = await Scan(s, guest, null);
        Assert.Equal((2, cappuccino), (next.Drinks.Length, next.SuggestedDrinkId));
        await Drink(s, guest, cappuccino);
        Assert.Equal(s.Seed.Drink, Assert.Single((await Scan(s, guest, null)).Drinks).DrinkId);
        await Fails<ValidationException>("DRINK_NOT_ELIGIBLE", async () => await Confirm(await Scanned(s, guest, cappuccino)));
    }

    [Fact]
    public async Task PermanentDiscountAppliesEveryTimeWithoutStampsOrLimit()
    {
        var s = await Setup(); var guest = Guid.NewGuid();
        s = await Republish(s, x => x with { Threshold = 6, EligibleDrinkIds = [], BenefitKind = LoyaltyBenefitKind.PermanentDiscount, DiscountPercent = 10 });
        Assert.Equal((1, 10), (s.Program.PublishedRule!.Threshold, s.Program.PublishedRule.DiscountPercent));
        for (var i = 0; i < 2; i++)
        {
            var scan = await Scan(s, guest, await Printed(s));
            Assert.Equal((LoyaltyVisitStatus.Ready, 0, LoyaltyVisitResult.Benefit), (scan.Status, scan.StampsNeeded, scan.NextResult));
            var visit = await Confirm(await Scanned(s, guest));
            Assert.Equal((LoyaltyVisitResult.Benefit, 10, 0, false, null), (visit.Result, visit.DiscountPercent, visit.Stamps, visit.BenefitReady, visit.NextVisitAtUtc));
        }
        s = await Republish(s, x => x with { Threshold = 3, EligibleDrinkIds = [s.Seed.Drink], BenefitKind = LoyaltyBenefitKind.FreeDrink, DiscountPercent = null });
        clock.Now = clock.Now.AddHours(3);
        Assert.Equal((1, 3), ((await Scan(s, guest, null)).Stamps + 1, (await Drink(s, guest)).StampsNeeded));
    }

    [Fact]
    public async Task StampsExpireOnlyWhenTheOwnerSetATerm()
    {
        var s = await Setup(); Guid patient = Guid.NewGuid(), late = Guid.NewGuid();
        await Drink(s, patient);
        s = await Republish(s, x => x with { StampValidityDays = 30 });
        await Drink(s, late);
        clock.Now = clock.Now.AddDays(400);
        Assert.Equal(1, (await Scan(s, patient, null)).Stamps);
        Assert.Equal(0, (await Scan(s, late, null)).Stamps);
        Assert.Equal(1, (await Drink(s, late)).Stamps);
        Assert.Equal(2, (await Drink(s, patient)).Stamps);
        await AssertLedgerMatchesCard(late);
    }

    [Fact]
    public async Task CafeWithoutProgramStillPrintsItsQrButOffersNoLoyalty()
    {
        var seed = await Seed(); var guest = Guid.NewGuid();
        var qr = await Visit(x => x.PrintedQrAsync(new(seed.Owner, seed.Shop.Id), Ct));
        Assert.Null(qr.ExpiresAtUtc);
        await Assert.ThrowsAsync<NotFoundException>(() => Visit(x => x.ScanAsync(new(guest, seed.Shop.PublicSlug!, Code(qr)), Ct)));
        var draft = await Setup(publish: false);
        await Assert.ThrowsAsync<NotFoundException>(() => Scan(draft, guest, null));
    }

    [Fact]
    public async Task LostOwnershipStopsQrAndStamps()
    {
        var s = await Setup(); var guest = Guid.NewGuid();
        var command = await Scanned(s, guest);
        await using (var db = fixture.Context(false))
        {
            var shop = await db.Shops.SingleAsync(x => x.Id == s.Seed.Shop.Id, Ct);
            shop.AssignOwner(Guid.NewGuid());
            await db.SaveChangesAsync(Ct);
        }
        await Assert.ThrowsAsync<NotFoundException>(() => Confirm(command));
        await Assert.ThrowsAsync<NotFoundException>(() => Scan(s, guest, null));
        await Assert.ThrowsAsync<NotFoundException>(() => Printed(s));
        await Assert.ThrowsAsync<ForbiddenException>(() => Phone(s));
    }

    [Fact]
    public async Task OldRegisterRefusesFullCardsAndOtherBenefitsInsteadOfGivingAWrongGift()
    {
        var s = await Setup(); var guest = Guid.NewGuid();
        s = await Republish(s, x => x with { Threshold = 1 });
        await Drink(s, guest);
        await using var db = fixture.Context(false);
        var card = await db.Set<LoyaltyMembership>().AsNoTracking().SingleAsync(x => x.UserId == guest, Ct);
        var issue = new IssueLoyaltyPresentationCommand(guest, Guid.NewGuid(), card.Id, "Accrual", null);
        await Fails<ConflictException>("GUEST_SCAN_REQUIRED", () => Qr(db).IssueAsync(issue, Ct));
        await Drink(s, guest);
        Assert.NotNull((await Qr(db).IssueAsync(issue, Ct)).Token);

        s = await Republish(s, x => x with { BenefitKind = LoyaltyBenefitKind.DrinkDiscount, DiscountPercent = 20 });
        await Fails<ConflictException>("GUEST_SCAN_REQUIRED", () => Qr(db).IssueAsync(issue with { RequestId = Guid.NewGuid() }, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => Store(db).JoinAsync(new(Guid.NewGuid(), s.Program.ProgramId, Guid.NewGuid()), Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => Store(db).GetPublicAsync(new(null, s.Seed.Shop.PublicSlug), Ct));
    }

    [Fact]
    public async Task VisitMigrationRollbackRefusesToLoseStamps()
    {
        var s = await Setup();
        await Drink(s, Guid.NewGuid());
        await using var db = fixture.Context(false);
        var current = Assert.Single(db.Database.GetMigrations(), x => x.EndsWith("_AddLoyaltyGuestVisits", StringComparison.Ordinal));
        var script = db.GetService<IMigrator>().GenerateScript(current, "20261224172000_UseSingleMenuUpdatedDate", MigrationsSqlGenerationOptions.NoTransactions);
        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(script, Ct));
        Assert.Contains("Loyalty guest visits exist", error.MessageText);
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
