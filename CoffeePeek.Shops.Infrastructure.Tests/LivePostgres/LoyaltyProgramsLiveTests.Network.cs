using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Application.PublicAddresses;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

/// <summary>One network: what may wait for what, and how many queries a wallet takes.</summary>
public sealed partial class LoyaltyProgramsLiveTests
{
    private async Task<(SetupData First, SetupData Second)> Network()
    {
        var seed = await Seed(); await using var db = fixture.Context(false); var store = Store(db);
        var city = new City("Network"); var other = ShopsLiveDatabase.NewShop("Network point", city.Id);
        other.AssignOwner(seed.Owner); other.SetPublicSlug("loyalty-" + Guid.NewGuid().ToString("N"));
        db.AddRange(city, other); await db.SaveChangesAsync(Ct);
        var business = await store.CreateBusinessAsync(new(seed.Owner, Guid.NewGuid(), "Network", [seed.Shop.Id, other.Id]), Ct);
        var program = await store.CreateProgramAsync(new(seed.Owner, business.BusinessId, Guid.NewGuid(),
            new("Network", 6, [seed.Drink], [seed.Drink], business.PointIds)), Ct);
        program = await store.PublishProgramAsync(new(seed.Owner, business.BusinessId, program.ProgramId, Guid.NewGuid(), 0), Ct);
        return (new(seed, business, program), new(seed with { Shop = other }, business, program));
    }

    /// <summary>A transaction that did the work and has not committed yet, as during a slow request.</summary>
    private async Task<T> WhileUncommitted<T>(Func<ShopsDbContext, Task> unfinished, Func<Task<T>> action)
    {
        await using var db = fixture.Context(false);
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        await unfinished(db);
        return await action().WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    private static Task HoldBusiness(ShopsDbContext db, SetupData s, string mode) => db.Database.ExecuteSqlRawAsync(
        $"SELECT 1 FROM \"LoyaltyBusinesses\" WHERE \"Id\" = {{0}} {mode}", [s.Business.BusinessId], Ct);

    [Fact]
    public async Task GuestsOfDifferentPointsDoNotWaitForEachOther()
    {
        var (first, second) = await Network(); Guid guest = Guid.NewGuid(), friend = Guid.NewGuid();
        var visit = await Scanned(second, friend);
        // The locks of an unfinished confirmation at the first point.
        var stamp = await WhileUncommitted(db => HoldBusiness(db, first, "FOR SHARE"), () => Confirm(visit));
        Assert.Equal(1, stamp.Stamps);

        var visits = await Task.WhenAll(Enumerable.Range(0, 20).Select(x => Scanned(x % 2 == 0 ? first : second, Guid.NewGuid())));
        Assert.All(await Task.WhenAll(visits.Select(Confirm)), x => Assert.Equal(1, x.Stamps));

        // One guest still has one card: two points at once give two stamps, not two cards.
        Assert.Equal([1, 2], (await Task.WhenAll(Confirm(await Scanned(first, guest)), Confirm(await Scanned(second, guest)))).Select(x => x.Stamps).Order());
        await AssertLedgerMatchesCard(guest);
    }

    [Fact]
    public async Task StampAndChangeOfRulesStillWaitForEachOther()
    {
        var (first, _) = await Network(); var visit = await Scanned(first, Guid.NewGuid());
        await Waits("FOR UPDATE", () => Confirm(visit));
        await Waits("FOR SHARE", () => Pause(first, true));

        async Task Waits(string mode, Func<Task> action)
        {
            await using var db = fixture.Context(false);
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            await HoldBusiness(db, first, mode);
            var waiting = action();
            await Assert.ThrowsAsync<TimeoutException>(() => waiting.WaitAsync(TimeSpan.FromMilliseconds(500), Ct));
            await tx.CommitAsync(Ct);
            await waiting;
        }
    }

    [Fact]
    public async Task ReportNeitherHoldsUpStampsNorWaitsForThem()
    {
        var (first, second) = await Network(); var from = clock.Now;
        await Confirm(await Scanned(first, Guid.NewGuid())); var visit = await Scanned(second, Guid.NewGuid());
        await using var db = fixture.Context(false);
        // A change that has not committed: the report shows the state before it instead of waiting.
        var summary = await WhileUncommitted(x => HoldBusiness(x, first, "FOR UPDATE"), () => Summary(first, from, from.AddDays(1)));
        Assert.Equal(1, summary.Stamps);
        Assert.Single((await WhileUncommitted(x => HoldBusiness(x, first, "FOR UPDATE"), () => Journal(first))).Items);

        // The report itself takes no row locks, so a stamp cannot meet one.
        using var probe = new ReadPerformanceCommandProbe(capturePlans: true);
        await using var reading = Probed(probe);
        var reports = Visits(reading);
        await reports.SummaryAsync(new(first.Seed.Owner, first.Seed.Shop.Id, from, from.AddDays(1)), Ct);
        await reports.JournalAsync(new(first.Seed.Owner, first.Seed.Shop.Id), Ct);
        Assert.NotEmpty(probe.Commands);
        Assert.DoesNotContain(probe.Commands, x => x.CommandText.Contains("FOR UPDATE") || x.CommandText.Contains("FOR SHARE"));
        Assert.Equal(1, (await Confirm(visit)).Stamps);
    }

    [Fact]
    public async Task WalletTakesTheSameNumberOfQueriesForAnySize()
    {
        var counts = new List<int>();
        foreach (var pairs in new[] { 1, 10, 50 })
        {
            var user = Guid.NewGuid();
            for (var n = 0; n < pairs; n++)
            {
                var s = await Setup(); await using var db = fixture.Context(false); var store = Store(db);
                var card = await store.JoinAsync(new(user, s.Program.ProgramId, Guid.NewGuid()), Ct);
                var offer = await store.CreateCampaignAsync(new(s.Seed.Owner, s.Business.BusinessId, s.Program.ProgramId, Guid.NewGuid(), Terms(s)), Ct);
                db.Add(new LoyaltyCoupon(s.Business.BusinessId, card.MembershipId, user, offer.CampaignId, null, null, offer.DrinkIds, 20, offer.ExpiresAtUtc, clock.Now));
                await db.SaveChangesAsync(Ct);
            }
            using var probe = new ReadPerformanceCommandProbe();
            await using var reading = Probed(probe);
            var wallet = await Store(reading).GetWalletAsync(new(user, Limit: 100), Ct);
            Assert.Equal((pairs, pairs), (wallet.Cards.Length, wallet.Coupons.Length));
            Assert.All(wallet.Cards, x => Assert.True(x.CanAccrue));
            Assert.All(wallet.Coupons, x => Assert.Equal("Available", x.Status));
            counts.Add(probe.Count);
        }
        Assert.Equal(counts[0], Assert.Single(counts.Distinct()));
        Assert.InRange(counts[0], 1, 11);
    }

    [Fact]
    public async Task WalletExpiresStampsOnlyOnTheCardsWhoseTermHasPassed()
    {
        var guest = Guid.NewGuid();
        var shortTerm = await Republish(await Setup(), x => x with { StampValidityDays = 30 }); var endless = await Setup();
        await Confirm(await Scanned(shortTerm, guest)); await Confirm(await Scanned(endless, guest));
        clock.Now = clock.Now.AddDays(31);
        await using var db = fixture.Context(false);
        var cards = (await Store(db).GetWalletAsync(new(guest), Ct)).Cards.ToDictionary(x => x.ProgramId, x => x.Progress);
        Assert.Equal((0, 1), (cards[shortTerm.Program.ProgramId], cards[endless.Program.ProgramId]));
    }

    private ShopsDbContext Probed(ReadPerformanceCommandProbe probe) =>
        new(new DbContextOptionsBuilder<ShopsDbContext>().UseNpgsql(fixture.ConnectionString, x => x.ConfigureDataSource(d => d.EnableDynamicJson()))
            .AddInterceptors(probe).Options, Options.Create(new PublicAddressOptions()));
}
