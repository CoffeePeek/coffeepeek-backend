using System.Text.Json;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Loyalty;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

public sealed partial class LoyaltyProgramsLiveTests
{
    private async Task<LoyaltyCampaignDto> Offer(ShopsDbContext db, SetupData s, int limit = 2,
        bool gift = false, bool publish = true)
    {
        var terms = Terms(s) with { Limit = limit };
        if (gift) terms = terms with { Kind = LoyaltyCampaignKind.Gift, DiscountPercent = null };
        var store = Store(db);
        var draft = await store.CreateCampaignAsync(new(s.Seed.Owner, s.Business.BusinessId,
            s.Program.ProgramId, Guid.NewGuid(), terms), Ct);
        return publish ? await store.PublishCampaignAsync(new(s.Seed.Owner, s.Business.BusinessId,
            draft.CampaignId, Guid.NewGuid(), draft.Revision), Ct) : draft;
    }

    private async Task AssertIssued(LoyaltyCampaignDto offer, int count)
    {
        await using var verify = fixture.Context(false);
        var campaign = await verify.Set<LoyaltyCampaign>().SingleAsync(x => x.Id == offer.CampaignId, Ct);
        Assert.Equal(count, campaign.IssuedCount);
        var coupons = await verify.Set<LoyaltyCoupon>().Where(x => x.CampaignId == offer.CampaignId)
            .Select(x => x.Id).ToArrayAsync(Ct);
        Assert.Equal(count, coupons.Length);
        Assert.Equal(count, await verify.Set<LoyaltyLedgerEntry>().CountAsync(x => x.BusinessId == offer.BusinessId &&
            x.Kind == LoyaltyLedgerKind.RewardIssued && x.StampDelta == 0 && x.OrderId == null &&
            x.CouponId != null && coupons.Contains(x.CouponId.Value), Ct));
        var onCampaign = await verify.Set<LoyaltyOperationReceipt>()
            .Where(x => x.BusinessId == offer.BusinessId && x.Operation == "ClaimCampaign")
            .Select(x => x.ResponseJson).ToArrayAsync(Ct);
        Assert.Equal(count, onCampaign.Count(x => JsonSerializer.Deserialize<LoyaltyClaimedCouponDto>(x,
            JsonSerializerOptions.Web)!.CampaignId == offer.CampaignId));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CampaignClaimPreservesTermsAcrossStopAndPauseAndDoesNotStartAnOrder(bool gift)
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var store = Store(db);
        var member = await JoinForQr(s, db);
        var offer = await Offer(db, s, gift: gift);
        var request = new ClaimLoyaltyCampaignCommand(member.ActorId, offer.CampaignId, Guid.NewGuid());
        clock.Now = offer.ExpiresAtUtc.AddMinutes(-2);
        var granted = await store.ClaimAsync(request, Ct);
        Assert.Equal(member.MembershipId, granted.MembershipId);
        Assert.Equal(offer.Kind, granted.Kind);
        Assert.Equal(offer.DiscountPercent, granted.DiscountPercent);
        Assert.Equal(offer.DrinkIds, granted.DrinkIds);
        Assert.Equal(offer.PointIds, granted.PointIds);
        Assert.Equal(offer.ExpiresAtUtc, granted.ExpiresAt);
        Assert.Equal(clock.Now, granted.ServerTime);
        await store.StopCampaignAsync(new(s.Seed.Owner, offer.BusinessId, offer.CampaignId, Guid.NewGuid(), offer.Revision), Ct);
        await store.PauseProgramAsync(new(s.Seed.Owner, offer.BusinessId, s.Program.ProgramId, Guid.NewGuid(), s.Program.Revision, true), Ct);
        var wallet = await store.GetWalletAsync(new(member.ActorId), Ct);
        Assert.Equal(0, Assert.Single(wallet.Cards).Progress);
        Assert.Equal(granted.CouponId, Assert.Single(wallet.Coupons).CouponId);
        Assert.Equal(granted.CouponId, Assert.Single((await store.GetHistoryAsync(new(member.ActorId, member.MembershipId), Ct)).Items).CouponId);
        var qr = Qr(db);
        var token = await qr.IssueAsync(member with { Purpose = "Redeem", CouponId = granted.CouponId }, Ct);
        var scan = await qr.ResolveAsync(new(s.Seed.Owner, token.Token, offer.PointIds.Single()), Ct);
        Assert.Equal(granted.CouponId, Assert.Single(scan.EligibleCoupons).CouponId);
        Assert.False(scan.CanAccrue);
        Assert.False(await db.Set<LoyaltyOrder>().AnyAsync(x => x.BusinessId == offer.BusinessId, Ct));
        clock.Now = granted.ExpiresAt;
        Assert.Equal("Expired", Assert.Single((await store.GetWalletAsync(new(member.ActorId), Ct)).Coupons).Status);
        Assert.Equal(JsonSerializer.Serialize(granted), JsonSerializer.Serialize(await store.ClaimAsync(request, Ct)));
        var repeat = await Assert.ThrowsAsync<ConflictException>(() => store.ClaimAsync(request with { RequestId = Guid.NewGuid() }, Ct));
        Assert.Equal("ALREADY_CLAIMED", repeat.ErrorCode);
        await AssertIssued(offer, 1);
    }

    [Fact]
    public async Task FinalCampaignSlotHasOneWinnerAcrossIndependentTransactions()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var offer = await Offer(db, s);
        var first = await JoinForQr(s, db);
        await Store(db).ClaimAsync(new(first.ActorId, offer.CampaignId, Guid.NewGuid()), Ct);
        var competitors = new List<Guid>();
        for (var i = 0; i < 6; i++) competitors.Add((await JoinForQr(s, db)).ActorId);

        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<string> Race(Guid actor)
        {
            await using var worker = fixture.Context(false);
            await go.Task.WaitAsync(Ct);
            try
            {
                await Store(worker).ClaimAsync(new(actor, offer.CampaignId, Guid.NewGuid()), Ct);
                return "Winner";
            }
            catch (ConflictException error) { return error.ErrorCode!; }
        }
        var tasks = competitors.Select(Race).ToArray();
        go.SetResult();
        var results = await Task.WhenAll(tasks);
        Assert.Single(results, x => x == "Winner");
        Assert.Equal(5, results.Count(x => x == "CAMPAIGN_LIMIT_REACHED"));
        await AssertIssued(offer, 2);
    }

    [Fact]
    public async Task ConcurrentRetryAndChangedCampaignAreBoundToOneMemberAndRequest()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var offer = await Offer(db, s);
        var second = await Offer(db, s);
        var member = await JoinForQr(s, db);
        var claim = new ClaimLoyaltyCampaignCommand(member.ActorId, offer.CampaignId, Guid.NewGuid());
        async Task<Guid> Race()
        {
            await using var worker = fixture.Context(false);
            return (await Store(worker).ClaimAsync(claim, Ct)).CouponId;
        }
        var ids = await Task.WhenAll(Race(), Race(), Race());
        Assert.Single(ids.Distinct());
        var changed = await Assert.ThrowsAsync<ConflictException>(() =>
            Store(db).ClaimAsync(claim with { CampaignId = second.CampaignId }, Ct));
        Assert.Equal("IDEMPOTENCY_CONFLICT", changed.ErrorCode);
        var other = await JoinForQr(s, db);
        Assert.NotEqual(ids[0], (await Store(db).ClaimAsync(claim with { ActorId = other.ActorId }, Ct)).CouponId);
        await AssertIssued(offer, 2);
        await AssertIssued(second, 0);
    }

    [Fact]
    public async Task OneMemberWithDifferentRequestIdsStillReceivesOnlyOneCoupon()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var offer = await Offer(db, s, limit: 3);
        var member = await JoinForQr(s, db);
        async Task<string> Race()
        {
            await using var worker = fixture.Context(false);
            try
            {
                await Store(worker).ClaimAsync(new(member.ActorId, offer.CampaignId, Guid.NewGuid()), Ct);
                return "Winner";
            }
            catch (ConflictException error) { return error.ErrorCode!; }
        }

        var results = await Task.WhenAll(Race(), Race(), Race());
        Assert.Single(results, x => x == "Winner");
        Assert.Equal(2, results.Count(x => x == "ALREADY_CLAIMED"));
        await AssertIssued(offer, 1);
    }

    [Fact]
    public async Task UsedCouponDoesNotReleaseQuotaOrAllowANewClaim()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var offer = await Offer(db, s, limit: 1);
        var member = await JoinForQr(s, db);
        var other = await JoinForQr(s, db);
        var request = new ClaimLoyaltyCampaignCommand(member.ActorId, offer.CampaignId, Guid.NewGuid());
        var store = Store(db);
        var result = await store.ClaimAsync(request, Ct);
        // Synthetic historical state only; no redemption route or mutation is part of claims.
        await db.Set<LoyaltyCoupon>().Where(x => x.Id == result.CouponId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, LoyaltyCouponStatus.Used), Ct);
        Assert.Equal("ALREADY_CLAIMED", (await Assert.ThrowsAsync<ConflictException>(() =>
            store.ClaimAsync(request with { RequestId = Guid.NewGuid() }, Ct))).ErrorCode);
        Assert.Equal("CAMPAIGN_LIMIT_REACHED", (await Assert.ThrowsAsync<ConflictException>(() =>
            store.ClaimAsync(request with { ActorId = other.ActorId }, Ct))).ErrorCode);
        await AssertIssued(offer, 1);
    }

    [Theory]
    [InlineData("draft", "RESOURCE_NOT_FOUND")]
    [InlineData("owner", "RESOURCE_NOT_FOUND")]
    [InlineData("other-business", "RESOURCE_NOT_FOUND")]
    [InlineData("changed-owner", "RESOURCE_NOT_FOUND")]
    [InlineData("inactive-drink", "COUPON_UNAVAILABLE")]
    [InlineData("stop", "COUPON_UNAVAILABLE")]
    [InlineData("expired", "COUPON_UNAVAILABLE")]
    [InlineData("paused", "PROGRAM_PAUSED")]
    [InlineData("empty-request", "INVALID_REQUEST")]
    [InlineData("guest", "AUTH_REQUIRED")]
    public async Task IneligibleClaimNeverConsumesQuota(string reason, string errorCode)
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var offer = await Offer(db, s, publish: reason != "draft");
        var member = await JoinForQr(s, db);
        var request = new ClaimLoyaltyCampaignCommand(member.ActorId, offer.CampaignId, Guid.NewGuid());
        var store = Store(db);
        switch (reason)
        {
            case "owner": request = request with { ActorId = s.Seed.Owner }; break;
            case "other-business": request = request with { ActorId = (await JoinForQr(await Setup(), db)).ActorId }; break;
            case "inactive-drink":
                await db.CoffeeDrinkDefinitions.Where(x => x.Id == s.Seed.Drink)
                    .ExecuteUpdateAsync(set => set.SetProperty(x => x.IsActive, false), Ct);
                break;
            case "changed-owner":
                var shop = await db.Shops.SingleAsync(x => x.Id == s.Seed.Shop.Id, Ct);
                shop.AssignOwner(Guid.NewGuid());
                shop.AdvanceProfileRevision();
                await db.SaveChangesAsync(Ct);
                break;
            case "stop":
                await store.StopCampaignAsync(new(s.Seed.Owner, offer.BusinessId, offer.CampaignId, Guid.NewGuid(), offer.Revision), Ct);
                break;
            case "paused":
                await store.PauseProgramAsync(new(s.Seed.Owner, offer.BusinessId, offer.ProgramId, Guid.NewGuid(), s.Program.Revision, true), Ct);
                break;
            case "expired": clock.Now = offer.ExpiresAtUtc; break;
            case "empty-request": request = request with { RequestId = Guid.Empty }; break;
            case "guest": request = request with { ActorId = Guid.Empty }; break;
        }
        var error = await Assert.ThrowsAnyAsync<BaseException>(() => store.ClaimAsync(request, Ct));
        Assert.Equal(errorCode, error.ErrorCode);
        await AssertIssued(offer, 0);
    }

    [Fact]
    public async Task ClaimFailureRollsBackCapacityBeforeRetry()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var offer = await Offer(db, s, limit: 1);
        var request = new ClaimLoyaltyCampaignCommand((await JoinForQr(s, db)).ActorId, offer.CampaignId, Guid.NewGuid());
        await using (var worker = fixture.Context(false))
        {
            worker.SavingChanges += (_, _) => throw new IOException("Synthetic interruption before receipt");
            await Assert.ThrowsAsync<IOException>(() => Store(worker).ClaimAsync(request, Ct));
        }
        await AssertIssued(offer, 0);
        await Store(db).ClaimAsync(request, Ct);
        await AssertIssued(offer, 1);
    }
}
