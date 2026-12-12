using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Loyalty;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class LoyaltyFoundationLiveTests : IClassFixture<ShopsLiveDatabase>
{
    private readonly ShopsLiveDatabase fixture;
    private static readonly DateTime Now = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);

    public LoyaltyFoundationLiveTests(ShopsLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }

    [Fact]
    public async Task CurrentMigrationMatchesModelAndDefensiveArraysRoundTrip()
    {
        await using var db = fixture.Context(false);
        var seed = await SeedAsync(db);
        db.ChangeTracker.Clear();
        Assert.False(db.Database.HasPendingModelChanges());
        var rule = await db.Set<LoyaltyRuleVersion>().SingleAsync(x => x.BusinessId == seed.Business.Id, TestContext.Current.CancellationToken);
        Assert.Equal(seed.Rule.EligibleDrinkIds, rule.EligibleDrinkIds);
        Assert.Equal(21, db.Model.GetEntityTypes().Select(x => x.GetTableName()).Distinct().Count(x => x?.StartsWith("Loyalty") == true));
    }

    [Fact]
    public async Task ForeignBusinessAndForeignUserCannotAttachCouponToMembership()
    {
        await using var db = fixture.Context(false);
        var first = await SeedAsync(db);
        var second = await SeedAsync(db);
        var foreign = Coupon(second, first.Member.Id, first.Member.UserId);
        db.Add(foreign);
        await ForeignKeyAsync(db);
        db.ChangeTracker.Clear();
        db.Add(Coupon(first, first.Member.Id, Guid.NewGuid()));
        await ForeignKeyAsync(db);
    }

    [Fact]
    public async Task CouponClaimRemainsUniqueAfterUse()
    {
        await using var db = fixture.Context(false);
        var seed = await SeedAsync(db);
        var coupon = Coupon(seed, seed.Member.Id, seed.Member.UserId);
        db.Add(coupon);
        db.Entry(coupon).Property(x => x.Status).CurrentValue = LoyaltyCouponStatus.Used;
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.Add(Coupon(seed, seed.Member.Id, seed.Member.UserId));
        await UniqueAsync(db);
    }

    [Fact]
    public async Task CouponOriginAndNullPercentCannotBypassChecks()
    {
        await using var db = fixture.Context(false);
        var seed = await SeedAsync(db);
        var coupon = Coupon(seed, seed.Member.Id, seed.Member.UserId);
        db.Add(coupon);
        db.Entry(coupon).Property(x => x.CampaignId).CurrentValue = null;
        await CheckAsync(db);
        db.ChangeTracker.Clear();
        var campaign = new LoyaltyCampaign(seed.Business.Id, seed.Program.Id, "Invalid through SQL", LoyaltyCampaignKind.Percent, 20, seed.Rule.EligibleDrinkIds, 1, Now.AddDays(1), Now);
        db.Add(campaign);
        db.Entry(campaign).Property(x => x.DiscountPercent).CurrentValue = null;
        await CheckAsync(db);
    }

    [Fact]
    public async Task PaperTransferAndRequestReceiptHaveIndependentScopedUniqueness()
    {
        await using var db = fixture.Context(false);
        var seed = await SeedAsync(db);
        db.Add(new LoyaltyPaperTransfer(seed.Business.Id, seed.Member.Id, seed.Business.OwnerUserId, 14, "Paper inspected", Now));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.Add(new LoyaltyPaperTransfer(seed.Business.Id, seed.Member.Id, seed.Business.OwnerUserId, 1, "Repeated", Now));
        await UniqueAsync(db);
        db.ChangeTracker.Clear();
        var request = Guid.NewGuid();
        db.Add(Receipt(seed, request));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.Add(Receipt(seed, request));
        await UniqueAsync(db);
    }

    [Fact]
    public async Task ReservationCompetitionAllowsOnlyOneLiveOrderPerCard()
    {
        await using var db = fixture.Context(false);
        var seed = await SeedAsync(db);
        async Task<bool> AttemptAsync()
        {
            await using var concurrent = fixture.Context(false);
            concurrent.Add(Order(seed));
            try { await concurrent.SaveChangesAsync(TestContext.Current.CancellationToken); return true; }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) { return false; }
        }
        var results = await Task.WhenAll(AttemptAsync(), AttemptAsync());
        Assert.Single(results, x => x);
        Assert.Single(results, x => !x);
    }

    [Fact]
    public async Task JournalAndReceiptRollbackTogetherAndLedgerIsAppendOnly()
    {
        await using var db = fixture.Context(false);
        var seed = await SeedAsync(db);
        var request = Guid.NewGuid();
        await using (var transaction = await db.Database.BeginTransactionAsync(TestContext.Current.CancellationToken))
        {
            db.Add(Entry(seed));
            db.Add(Receipt(seed, request));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            await transaction.RollbackAsync(TestContext.Current.CancellationToken);
        }
        db.ChangeTracker.Clear();
        Assert.Empty(await db.Set<LoyaltyLedgerEntry>().Where(x => x.BusinessId == seed.Business.Id).ToArrayAsync(TestContext.Current.CancellationToken));
        Assert.Empty(await db.Set<LoyaltyOperationReceipt>().Where(x => x.BusinessId == seed.Business.Id).ToArrayAsync(TestContext.Current.CancellationToken));
        var entry = Entry(seed);
        db.Add(entry);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var update = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"LoyaltyLedgerEntries\" SET \"StampDelta\"=2 WHERE \"BusinessId\"={seed.Business.Id} AND \"Id\"={entry.Id}", TestContext.Current.CancellationToken));
        Assert.Equal(PostgresErrorCodes.CheckViolation, update.SqlState);
        var delete = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"LoyaltyLedgerEntries\" WHERE \"BusinessId\"={seed.Business.Id} AND \"Id\"={entry.Id}", TestContext.Current.CancellationToken));
        Assert.Equal(PostgresErrorCodes.CheckViolation, delete.SqlState);
        var truncate = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("TRUNCATE TABLE \"LoyaltyLedgerEntries\" CASCADE", TestContext.Current.CancellationToken));
        Assert.Equal(PostgresErrorCodes.CheckViolation, truncate.SqlState);
    }

    [Fact]
    public async Task ActiveProgramRequiresMatchingRuleVersionAndIsUniqueWithinBusiness()
    {
        await using var db = fixture.Context(false);
        var seed = await SeedAsync(db);
        db.Entry(seed.Program).Property(x => x.Status).CurrentValue = LoyaltyProgramStatus.Active;
        await CheckAsync(db);
        db.Entry(seed.Program).Property(x => x.CurrentRuleVersionId).CurrentValue = seed.Rule.Id;
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var otherProgram = new LoyaltyProgram(seed.Business.Id, "Second", Now);
        var otherRule = new LoyaltyRuleVersion(seed.Business.Id, otherProgram.Id, 1, 8, seed.Rule.EligibleDrinkIds, seed.Rule.RewardDrinkIds, false, 90, Now);
        db.AddRange(otherProgram, otherRule);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.Entry(otherProgram).Property(x => x.CurrentRuleVersionId).CurrentValue = otherRule.Id;
        db.Entry(otherProgram).Property(x => x.Status).CurrentValue = LoyaltyProgramStatus.Active;
        await UniqueAsync(db);
    }

    [Fact]
    public async Task MovingPointRetainsInactiveBindingButAllowsOnlyOneActiveBinding()
    {
        await using var db = fixture.Context(false);
        var first = await SeedAsync(db);
        var second = await SeedAsync(db);
        var replacement = new LoyaltyPoint(second.Business.Id, first.Point.ShopId, 0, Now);
        db.Add(replacement);
        await UniqueAsync(db);
        db.ChangeTracker.Clear();
        var old = await db.Set<LoyaltyPoint>().SingleAsync(x => x.BusinessId == first.Business.Id, TestContext.Current.CancellationToken);
        db.Entry(old).Property(x => x.IsActive).CurrentValue = false;
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.Add(replacement);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, await db.Set<LoyaltyPoint>().CountAsync(x => x.ShopId == first.Point.ShopId, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RestoringOneRedemptionCannotCreateDuplicateRestorationRecords()
    {
        await using var db = fixture.Context(false);
        var seed = await SeedAsync(db);
        var coupon = Coupon(seed, seed.Member.Id, seed.Member.UserId);
        db.Add(coupon);
        var redemption = new LoyaltyLedgerEntry(seed.Business.Id, seed.Member.Id, seed.Business.OwnerUserId, null, coupon.Id, null, LoyaltyLedgerKind.CouponRedeemed, 0, null, Now);
        db.Add(redemption);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.Add(new LoyaltyCouponRestoration(seed.Business.Id, coupon.Id, redemption.Id, seed.Business.OwnerUserId, "Order cancelled", Now));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.Add(new LoyaltyCouponRestoration(seed.Business.Id, coupon.Id, redemption.Id, seed.Business.OwnerUserId, "Repeated correction", Now));
        await UniqueAsync(db);
    }

    private static async Task<Seed> SeedAsync(ShopsDbContext db)
    {
        var city = new City("Loyalty test city " + Guid.NewGuid().ToString("N"));
        var shop = ShopsLiveDatabase.NewShop("Loyalty test shop " + Guid.NewGuid().ToString("N"), city.Id);
        var business = new LoyaltyBusiness(Guid.NewGuid(), "Synthetic business", Now);
        var point = new LoyaltyPoint(business.Id, shop.Id, 0, Now);
        var program = new LoyaltyProgram(business.Id, "Card", Now);
        var rule = new LoyaltyRuleVersion(business.Id, program.Id, 1, 6, [Guid.NewGuid()], [Guid.NewGuid()], false, 90, Now);
        var member = new LoyaltyMembership(business.Id, program.Id, Guid.NewGuid(), rule.Id, 6, Now);
        var campaign = new LoyaltyCampaign(business.Id, program.Id, "Campaign", LoyaltyCampaignKind.Gift, null, rule.RewardDrinkIds, 100, Now.AddDays(30), Now);
        db.AddRange(city, shop, business, point, program, rule, member, campaign);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return new(business, point, program, rule, member, campaign);
    }

    private static LoyaltyCoupon Coupon(Seed seed, Guid member, Guid user) => new(seed.Business.Id, member, user, seed.Campaign.Id, null, null, seed.Rule.RewardDrinkIds, null, Now.AddDays(30), Now);
    private static LoyaltyOrder Order(Seed seed) => new(seed.Business.Id, Guid.NewGuid(), seed.Member.Id, seed.Point.Id, seed.Business.OwnerUserId, new string('a',64), Now.AddMinutes(5), Now);
    private static LoyaltyLedgerEntry Entry(Seed seed) => new(seed.Business.Id, seed.Member.Id, seed.Business.OwnerUserId, null, null, null, LoyaltyLedgerKind.StampCredit, 1, null, Now);
    private static LoyaltyOperationReceipt Receipt(Seed seed, Guid request) => new(seed.Business.Id, seed.Business.OwnerUserId, request, "confirm", new string('a',64), "{}", Now);
    private static Task UniqueAsync(ShopsDbContext db) => ExpectAsync(db, PostgresErrorCodes.UniqueViolation);
    private static Task ForeignKeyAsync(ShopsDbContext db) => ExpectAsync(db, PostgresErrorCodes.ForeignKeyViolation);
    private static Task CheckAsync(ShopsDbContext db) => ExpectAsync(db, PostgresErrorCodes.CheckViolation);
    private static async Task ExpectAsync(ShopsDbContext db, string sqlState)
    {
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.Equal(sqlState, Assert.IsType<PostgresException>(error.InnerException).SqlState);
    }
    private sealed record Seed(LoyaltyBusiness Business, LoyaltyPoint Point, LoyaltyProgram Program, LoyaltyRuleVersion Rule, LoyaltyMembership Member, LoyaltyCampaign Campaign);
}
