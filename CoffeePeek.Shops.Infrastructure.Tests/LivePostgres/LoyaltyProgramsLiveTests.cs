using System.Text.Json;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;
using CoffeePeek.Shops.Infrastructure.Loyalty;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Loyalty;
using CoffeePeek.Shops.Persistance.Menu;
using CoffeePeek.Shops.Persistance.Ownership;
using CoffeePeek.Testing;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;
[Trait("Category", LivePostgresServer.Category)]
public sealed partial class LoyaltyProgramsLiveTests : IClassFixture<ShopsLiveDatabase>
{
    private readonly ShopsLiveDatabase fixture;
    private readonly ILoyaltyPageCodec pages = new LoyaltyPageCodec(new EphemeralDataProtectionProvider());
    private readonly Clock clock = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    public LoyaltyProgramsLiveTests(ShopsLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }
    [Fact]
    public async Task BootstrapRequiresCurrentOwnerAndIsIdempotentWithoutDuplicateBindings()
    {
        var seed = await Seed(); var request = new CreateLoyaltyBusinessCommand(seed.Owner, Guid.NewGuid(), "Group", [seed.Shop.Id]);
        await using var db = fixture.Context(false); var store = Store(db);
        await Assert.ThrowsAsync<NotFoundException>(() => store.CreateBusinessAsync(request with { ActorId = Guid.NewGuid() }, Ct));
        var first = await store.CreateBusinessAsync(request, Ct);
        Assert.Equal(first.BusinessId, (await store.CreateBusinessAsync(request, Ct)).BusinessId);
        await Assert.ThrowsAsync<ConflictException>(() => store.CreateBusinessAsync(request with { Title = "Other" }, Ct));
        Assert.Single(await db.Set<LoyaltyPoint>().Where(x => x.BusinessId == first.BusinessId).ToArrayAsync(Ct));
    }
    [Fact]
    public async Task ConcurrentGroupingOfSameShopHasOneWinner()
    {
        var seed = await Seed();
        async Task<bool> TryGroup()
        {
            await using var db = fixture.Context(false);
            try { await Store(db).CreateBusinessAsync(new(seed.Owner, Guid.NewGuid(), "Race", [seed.Shop.Id]), Ct); return true; }
            catch (ConflictException) { return false; }
        }
        Assert.Single((await Task.WhenAll(TryGroup(), TryGroup())).Where(x => x));
    }
    [Fact]
    public async Task GuestCannotSeeDraftOrPrivateTermsAndOnlyPublishedCampaignsAreReturned()
    {
        var setup = await Setup(false);
        await using var db = fixture.Context(false); var store = Store(db);
        await Assert.ThrowsAsync<NotFoundException>(() => store.GetPublicAsync(new(setup.Program.ProgramId, null), Ct));
        var published = await store.PublishProgramAsync(new(setup.Seed.Owner, setup.Business.BusinessId, setup.Program.ProgramId, Guid.NewGuid(), 0), Ct);
        var campaign = await store.CreateCampaignAsync(new(setup.Seed.Owner, setup.Business.BusinessId, published.ProgramId, Guid.NewGuid(), Terms(setup)), Ct);
        Assert.Empty((await store.GetPublicAsync(new(published.ProgramId, null), Ct)).Campaigns);
        await store.PublishCampaignAsync(new(setup.Seed.Owner, setup.Business.BusinessId, campaign.CampaignId, Guid.NewGuid(), 0), Ct);
        var view = await store.GetPublicAsync(new(null, setup.Seed.Shop.PublicSlug), Ct);
        Assert.Single(view.Campaigns);
        var json = JsonSerializer.Serialize(view);
        Assert.DoesNotContain("OwnerUserId", json); Assert.DoesNotContain("Draft", json); Assert.DoesNotContain("IssuedCount", json);
        await Assert.ThrowsAsync<NotFoundException>(() => store.GetOwnerProgramAsync(new(Guid.NewGuid(), setup.Business.BusinessId, published.ProgramId), Ct));
    }
    [Fact]
    public async Task ConcurrentJoinIsOnceOnlyAndPauseStopsNewEnrollmentButRetainsExistingCard()
    {
        var setup = await Setup(); var user = Guid.NewGuid();
        async Task<LoyaltyCardDto> Join()
        {
            await using var db = fixture.Context(false);
            return await Store(db).JoinAsync(new(user, setup.Program.ProgramId, Guid.NewGuid()), Ct);
        }
        var results = await Task.WhenAll(Join(), Join()); Assert.Equal(results[0].MembershipId, results[1].MembershipId);
        await using var verify = fixture.Context(false); var store = Store(verify);
        var paused = await store.PauseProgramAsync(new(setup.Seed.Owner, setup.Business.BusinessId, setup.Program.ProgramId, Guid.NewGuid(), setup.Program.Revision, true), Ct);
        await Assert.ThrowsAsync<ConflictException>(() => store.JoinAsync(new(Guid.NewGuid(), setup.Program.ProgramId, Guid.NewGuid()), Ct));
        Assert.Equal(results[0].MembershipId, (await store.JoinAsync(new(user, setup.Program.ProgramId, Guid.NewGuid()), Ct)).MembershipId);
        Assert.False(Assert.Single((await store.GetWalletAsync(new(user), Ct)).Cards).CanAccrue);
        await store.PauseProgramAsync(new(setup.Seed.Owner, setup.Business.BusinessId, setup.Program.ProgramId, Guid.NewGuid(), paused.Revision, false), Ct);
        Assert.True(Assert.Single((await store.GetWalletAsync(new(user), Ct)).Cards).CanAccrue);
    }
    [Fact]
    public async Task NewVersionLeavesStartedCardOnOldSnapshotAndStaleWritesRollback()
    {
        var setup = await Setup(); var user = Guid.NewGuid();
        await using var db = fixture.Context(false); var store = Store(db);
        var card = await store.JoinAsync(new(user, setup.Program.ProgramId, Guid.NewGuid()), Ct);
        var next = setup.Program.Draft with { Threshold = 8, Name = "Next" };
        await Assert.ThrowsAsync<ConflictException>(() => store.SaveDraftAsync(new(setup.Seed.Owner, setup.Business.BusinessId, setup.Program.ProgramId, Guid.NewGuid(), 0, next), Ct));
        var draft = await store.SaveDraftAsync(new(setup.Seed.Owner, setup.Business.BusinessId, setup.Program.ProgramId, Guid.NewGuid(), setup.Program.Revision, next), Ct);
        await store.PublishProgramAsync(new(setup.Seed.Owner, setup.Business.BusinessId, setup.Program.ProgramId, Guid.NewGuid(), draft.Revision), Ct);
        var old = Assert.Single((await store.GetWalletAsync(new(user), Ct)).Cards);
        Assert.Equal(card.Rule.RuleVersionId, old.Rule.RuleVersionId); Assert.Equal(6, old.Rule.Threshold); Assert.Equal(8, old.NextRule!.Threshold);
        Assert.Equal(8, (await store.JoinAsync(new(Guid.NewGuid(), setup.Program.ProgramId, Guid.NewGuid()), Ct)).Rule.Threshold);
    }
    [Fact]
    public async Task CampaignPublishedTermsAndIssuedCouponSurviveStopAndExpiryReadDoesNotWrite()
    {
        var setup = await Setup(); var user = Guid.NewGuid();
        await using var db = fixture.Context(false); var store = Store(db);
        var card = await store.JoinAsync(new(user, setup.Program.ProgramId, Guid.NewGuid()), Ct);
        var draft = await store.CreateCampaignAsync(new(setup.Seed.Owner, setup.Business.BusinessId, setup.Program.ProgramId, Guid.NewGuid(), Terms(setup)), Ct);
        var published = await store.PublishCampaignAsync(new(setup.Seed.Owner, setup.Business.BusinessId, draft.CampaignId, Guid.NewGuid(), 0), Ct);
        var coupon = new LoyaltyCoupon(setup.Business.BusinessId, card.MembershipId, user, draft.CampaignId, null, null,
            draft.DrinkIds, draft.DiscountPercent, draft.ExpiresAtUtc, clock.Now);
        db.Add(coupon); await db.SaveChangesAsync(Ct);
        await Assert.ThrowsAsync<ConflictException>(() => store.EditCampaignAsync(new(setup.Seed.Owner, setup.Business.BusinessId, draft.CampaignId, Guid.NewGuid(), published.Revision, Terms(setup) with { Limit = 99 }), Ct));
        await store.StopCampaignAsync(new(setup.Seed.Owner, setup.Business.BusinessId, draft.CampaignId, Guid.NewGuid(), published.Revision), Ct);
        Assert.Empty((await store.GetPublicAsync(new(setup.Program.ProgramId, null), Ct)).Campaigns);
        clock.Now = draft.ExpiresAtUtc;
        Assert.Equal("Expired", Assert.Single((await store.GetWalletAsync(new(user), Ct)).Coupons).Status);
        Assert.Equal(LoyaltyCouponStatus.Available, (await db.Set<LoyaltyCoupon>().AsNoTracking().SingleAsync(x => x.Id == coupon.Id, Ct)).Status);
        Assert.Equal(draft.ExpiresAtUtc, coupon.ExpiresAtUtc);
    }
    [Fact]
    public async Task WalletAndHistoryPaginationAreBoundToAccountAndResourceWithoutPrivateAuditFields()
    {
        var setup = await Setup(); var user = Guid.NewGuid();
        await using var db = fixture.Context(false); var store = Store(db);
        var card = await store.JoinAsync(new(user, setup.Program.ProgramId, Guid.NewGuid()), Ct);
        var campaign = await store.CreateCampaignAsync(new(setup.Seed.Owner, setup.Business.BusinessId, setup.Program.ProgramId, Guid.NewGuid(), Terms(setup)), Ct);
        db.Add(new LoyaltyCoupon(setup.Business.BusinessId, card.MembershipId, user, campaign.CampaignId, null, null, campaign.DrinkIds, 20, campaign.ExpiresAtUtc, clock.Now));
        for (var n = 0; n < 3; n++) db.Add(new LoyaltyLedgerEntry(setup.Business.BusinessId, card.MembershipId, setup.Seed.Owner, null, null, null, LoyaltyLedgerKind.StampCredit, 1, "Private owner reason", clock.Now));
        await db.SaveChangesAsync(Ct);
        var one = await store.GetWalletAsync(new(user, Limit: 1), Ct); Assert.NotNull(one.NextCursor);
        var two = await store.GetWalletAsync(new(user, one.NextCursor, 1), Ct); Assert.Null(two.NextCursor);
        Assert.Equal(2, one.Cards.Length + one.Coupons.Length + two.Cards.Length + two.Coupons.Length);
        await Assert.ThrowsAsync<ValidationException>(() => store.GetWalletAsync(new(Guid.NewGuid(), one.NextCursor, 1), Ct));
        var history = await store.GetHistoryAsync(new(user, card.MembershipId, Limit: 1), Ct);
        var second = await store.GetHistoryAsync(new(user, card.MembershipId, history.NextCursor, 2), Ct);
        Assert.Equal(3, history.Items.Concat(second.Items).Select(x => x.EntryId).Distinct().Count());
        Assert.DoesNotContain("Private owner reason", JsonSerializer.Serialize(history)); Assert.DoesNotContain("ActorId", JsonSerializer.Serialize(history));
        await Assert.ThrowsAsync<NotFoundException>(() => store.GetHistoryAsync(new(Guid.NewGuid(), card.MembershipId), Ct));
        await Assert.ThrowsAsync<ValidationException>(() => store.GetWalletAsync(new(user, history.NextCursor), Ct));
        Assert.Empty((await store.GetWalletAsync(new(Guid.NewGuid()), Ct)).Cards);
    }
    [Fact]
    public async Task ReusedRequestCannotJoinAnotherProgramInSameBusiness()
    {
        var setup = await Setup(); var user = Guid.NewGuid(); var request = Guid.NewGuid();
        await using var db = fixture.Context(false); var store = Store(db);
        await store.JoinAsync(new(user, setup.Program.ProgramId, request), Ct);
        var another = await store.CreateProgramAsync(new(setup.Seed.Owner, setup.Business.BusinessId, Guid.NewGuid(), setup.Program.Draft), Ct);
        await Assert.ThrowsAsync<ConflictException>(() => store.JoinAsync(new(user, another.ProgramId, request), Ct));
        await Assert.ThrowsAsync<ConflictException>(() => store.PublishProgramAsync(new(setup.Seed.Owner, setup.Business.BusinessId, another.ProgramId, Guid.NewGuid(), 0), Ct));
    }
    [Fact]
    public async Task DraftValidationRejectsInactiveDrinksForeignPointsAndUnavailablePublication()
    {
        var setup = await Setup(false); var foreign = await Setup(false);
        await using var db = fixture.Context(false); var store = Store(db);
        await Assert.ThrowsAsync<NotFoundException>(() => store.SaveDraftAsync(new(setup.Seed.Owner, setup.Business.BusinessId, setup.Program.ProgramId, Guid.NewGuid(), 0, setup.Program.Draft with { PointIds = foreign.Business.PointIds }), Ct));
        var drink = await db.CoffeeDrinkDefinitions.SingleAsync(x => x.Id == setup.Seed.Drink, Ct);
        drink.Update(drink.NameRu, drink.NameEn, drink.Category, drink.Aliases, drink.SortOrder, false); await db.SaveChangesAsync(Ct);
        await Assert.ThrowsAsync<ValidationException>(() => store.PublishProgramAsync(new(setup.Seed.Owner, setup.Business.BusinessId, setup.Program.ProgramId, Guid.NewGuid(), 0), Ct));
        Assert.Empty(await db.Set<LoyaltyRuleVersion>().Where(x => x.BusinessId == setup.Business.BusinessId).ToArrayAsync(Ct));
    }
    [Fact]
    public async Task NewMigrationMatchesModelAndRefusesPopulatedDown()
    {
        var setup = await Setup(false); await using var db = fixture.Context(false);
        Assert.False(db.Database.HasPendingModelChanges());
        const string current = "20261214100200_AddLoyaltyPrograms";
        var script = db.GetService<IMigrator>().GenerateScript(current, "20261214100100_AddLoyaltyStaffAccess", MigrationsSqlGenerationOptions.NoTransactions);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(script, Ct));
        Assert.Contains("Loyalty program data exists", ex.MessageText);
        Assert.Contains(current, await db.Database.GetAppliedMigrationsAsync(Ct));
    }
    [Fact]
    public async Task ConcurrentPublicationHasOneWinnerAndLeavesNoOrphanVersionOrReceipt()
    {
        var setup = await Setup(false);
        async Task<bool> Publish()
        {
            await using var db = fixture.Context(false);
            try { await Store(db).PublishProgramAsync(new(setup.Seed.Owner, setup.Business.BusinessId, setup.Program.ProgramId, Guid.NewGuid(), 0), Ct); return true; }
            catch (ConflictException) { return false; }
        }
        Assert.Single(await Task.WhenAll(Publish(), Publish()), x => x);
        await using var verify = fixture.Context(false);
        Assert.Single(await verify.Set<LoyaltyRuleVersion>().Where(x => x.BusinessId == setup.Business.BusinessId).ToArrayAsync(Ct));
        Assert.Single(await verify.Set<LoyaltyOperationReceipt>().Where(x => x.BusinessId == setup.Business.BusinessId && x.Operation == "PublishProgram").ToArrayAsync(Ct));
    }
    [Fact]
    public async Task ReservedCouponIsReadOnlyAndExpiryReleasesPresentationWithoutMutatingOrder()
    {
        var setup = await Setup(); var user = Guid.NewGuid(); await using var db = fixture.Context(false); var store = Store(db);
        var card = await store.JoinAsync(new(user, setup.Program.ProgramId, Guid.NewGuid()), Ct);
        var campaign = await store.CreateCampaignAsync(new(setup.Seed.Owner, setup.Business.BusinessId, setup.Program.ProgramId, Guid.NewGuid(), Terms(setup)), Ct);
        var coupon = new LoyaltyCoupon(setup.Business.BusinessId, card.MembershipId, user, campaign.CampaignId, null, null, campaign.DrinkIds, 20, campaign.ExpiresAtUtc, clock.Now);
        var order = new LoyaltyOrder(setup.Business.BusinessId, Guid.NewGuid(), card.MembershipId, setup.Business.PointIds.Single(), setup.Seed.Owner, new string('A', 64), clock.Now.AddMinutes(5), clock.Now);
        db.AddRange(coupon, order); db.Entry(order).Property(x => x.SelectedCouponId).CurrentValue = coupon.Id; await db.SaveChangesAsync(Ct);
        var first = Assert.Single((await store.GetWalletAsync(new(user), Ct)).Coupons);
        Assert.Equal("Reserved", first.Status); Assert.False(first.CanPresent);
        clock.Now = clock.Now.AddMinutes(5);
        Assert.Equal("Available", Assert.Single((await store.GetWalletAsync(new(user), Ct)).Coupons).Status);
        Assert.Equal(LoyaltyOrderState.Reserved, (await db.Set<LoyaltyOrder>().AsNoTracking().SingleAsync(x => x.Id == order.Id, Ct)).State);
        await Assert.ThrowsAsync<ValidationException>(() => store.GetWalletAsync(new(user, ""), Ct));
        await Assert.ThrowsAsync<ValidationException>(() => store.GetWalletAsync(new(user, Limit: 101), Ct));
    }
    [Fact]
    public async Task PointChangesBindOnlyNewCardsAndDoNotRewritePublishedCampaignScope()
    {
        var seed = await Seed(); await using var db = fixture.Context(false); var store = Store(db);
        var city = new City("Second point"); var other = ShopsLiveDatabase.NewShop("Second point", city.Id);
        other.AssignOwner(seed.Owner); other.SetPublicSlug("loyalty-" + Guid.NewGuid().ToString("N")); db.AddRange(city, other); await db.SaveChangesAsync(Ct);
        var business = await store.CreateBusinessAsync(new(seed.Owner, Guid.NewGuid(), "Two points", [seed.Shop.Id, other.Id]), Ct);
        var oldPoint = business.PointIds[Array.IndexOf(business.ShopIds, seed.Shop.Id)];
        var newPoint = business.PointIds[Array.IndexOf(business.ShopIds, other.Id)];
        var input = new LoyaltyRuleInput("Old", 6, [seed.Drink], [seed.Drink], [oldPoint]);
        var program = await store.CreateProgramAsync(new(seed.Owner, business.BusinessId, Guid.NewGuid(), input), Ct);
        program = await store.PublishProgramAsync(new(seed.Owner, business.BusinessId, program.ProgramId, Guid.NewGuid(), 0), Ct);
        var user = Guid.NewGuid(); await store.JoinAsync(new(user, program.ProgramId, Guid.NewGuid()), Ct);
        var campaign = await store.CreateCampaignAsync(new(seed.Owner, business.BusinessId, program.ProgramId, Guid.NewGuid(), new("Old-point offer", LoyaltyCampaignKind.Gift, null, [seed.Drink], [oldPoint], 10, clock.Now.AddDays(1))), Ct);
        await store.PublishCampaignAsync(new(seed.Owner, business.BusinessId, campaign.CampaignId, Guid.NewGuid(), 0), Ct);
        var next = await store.SaveDraftAsync(new(seed.Owner, business.BusinessId, program.ProgramId, Guid.NewGuid(), program.Revision, input with { Threshold = 8, PointIds = [newPoint] }), Ct);
        await store.PublishProgramAsync(new(seed.Owner, business.BusinessId, program.ProgramId, Guid.NewGuid(), next.Revision), Ct);
        Assert.Equal(new[] { oldPoint }, Assert.Single((await store.GetWalletAsync(new(user), Ct)).Cards).Rule.PointIds);
        Assert.Equal(new[] { newPoint }, (await store.JoinAsync(new(Guid.NewGuid(), program.ProgramId, Guid.NewGuid()), Ct)).Rule.PointIds);
        var publicOldShop = await store.GetPublicAsync(new(null, seed.Shop.PublicSlug), Ct);
        Assert.Equal(new[] { oldPoint }, Assert.Single(publicOldShop.Campaigns).PointIds);
        var claim = await store.ClaimAsync(new(user, campaign.CampaignId, Guid.NewGuid()), Ct);
        Assert.Equal(new[] { oldPoint }, claim.PointIds);
    }
    [Fact]
    public async Task OwnerCanDiscoverGroupsDraftsAndCampaignsAfterLosingLocalIds()
    {
        var setup = await Setup(); await using var db = fixture.Context(false); var store = Store(db);
        var otherDraft = await store.CreateProgramAsync(new(setup.Seed.Owner, setup.Business.BusinessId, Guid.NewGuid(), setup.Program.Draft), Ct);
        var first = await store.GetOwnerProgramsAsync(new(setup.Seed.Owner, setup.Business.BusinessId, Limit: 1), Ct);
        var second = await store.GetOwnerProgramsAsync(new(setup.Seed.Owner, setup.Business.BusinessId, first.NextCursor, 1), Ct);
        Assert.Equal(2, first.Items.Concat(second.Items).Select(x => x.ProgramId).Distinct().Count());
        var businesses = await store.GetOwnerBusinessesAsync(new(setup.Seed.Owner), Ct);
        Assert.Equal(setup.Business.BusinessId, Assert.Single(businesses.Items).BusinessId);
        Assert.Empty((await store.GetOwnerBusinessesAsync(new(Guid.NewGuid()), Ct)).Items);
        await store.CreateCampaignAsync(new(setup.Seed.Owner, setup.Business.BusinessId, setup.Program.ProgramId, Guid.NewGuid(), Terms(setup)), Ct);
        await store.CreateCampaignAsync(new(setup.Seed.Owner, setup.Business.BusinessId, setup.Program.ProgramId, Guid.NewGuid(), Terms(setup)), Ct);
        var offers = await store.GetOwnerCampaignsAsync(new(setup.Seed.Owner, setup.Business.BusinessId, setup.Program.ProgramId, Limit: 1), Ct);
        var more = await store.GetOwnerCampaignsAsync(new(setup.Seed.Owner, setup.Business.BusinessId, setup.Program.ProgramId, offers.NextCursor, 1), Ct);
        Assert.Equal(2, offers.Items.Concat(more.Items).Select(x => x.CampaignId).Distinct().Count());
        await Assert.ThrowsAsync<NotFoundException>(() => store.GetOwnerProgramsAsync(new(Guid.NewGuid(), setup.Business.BusinessId), Ct));
        await Assert.ThrowsAsync<ValidationException>(() => store.GetOwnerCampaignsAsync(new(setup.Seed.Owner, setup.Business.BusinessId, setup.Program.ProgramId, first.NextCursor), Ct));
    }
    private LoyaltyProgramStore Store(ShopsDbContext db) => new(db, new LoyaltyShopAccess(db), new LoyaltyShopDirectory(db), new LoyaltyDrinkEligibility(db), pages, clock);
    private async Task<SetupData> Setup(bool publish = true)
    {
        var seed = await Seed(); await using var db = fixture.Context(false); var store = Store(db);
        var business = await store.CreateBusinessAsync(new(seed.Owner, Guid.NewGuid(), "Synthetic business", [seed.Shop.Id]), Ct);
        var rules = new LoyaltyRuleInput("Loyalty", 6, [seed.Drink], [seed.Drink], business.PointIds);
        var program = await store.CreateProgramAsync(new(seed.Owner, business.BusinessId, Guid.NewGuid(), rules), Ct);
        if (publish) program = await store.PublishProgramAsync(new(seed.Owner, business.BusinessId, program.ProgramId, Guid.NewGuid(), 0), Ct);
        return new(seed, business, program);
    }
    private async Task<SeedData> Seed()
    {
        await using var db = fixture.Context(false); var owner = Guid.NewGuid(); var city = new City("Loyalty program test");
        var shop = ShopsLiveDatabase.NewShop("Loyalty public shop", city.Id); shop.AssignOwner(owner); shop.SetPublicSlug("loyalty-" + Guid.NewGuid().ToString("N"));
        var id = Guid.NewGuid(); var drink = CoffeeDrinkDefinition.CreateWithId(id, "loyalty-" + id.ToString("N"), "Латте", "Latte", CoffeeDrinkCategory.Espresso, "", 1);
        db.AddRange(city, shop, drink); await db.SaveChangesAsync(Ct); return new(owner, shop, id);
    }
    private LoyaltyCampaignInput Terms(SetupData s) => new("Offer", LoyaltyCampaignKind.Percent, 20, [s.Seed.Drink], s.Business.PointIds, 10, clock.Now.AddDays(1));
    private sealed record SeedData(Guid Owner, CoffeeShop Shop, Guid Drink);
    private sealed record SetupData(SeedData Seed, LoyaltyBusinessDto Business, LoyaltyOwnerProgramDto Program);
    private sealed class Clock : TimeProvider
    {
        public DateTime Now { get; set; } = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);
        /// <summary>Set it to let time pass between two readings, as it does in production.</summary>
        public TimeSpan Step { get; set; }
        public override DateTimeOffset GetUtcNow() { var now = Now; Now += Step; return new(now); }
    }
}
