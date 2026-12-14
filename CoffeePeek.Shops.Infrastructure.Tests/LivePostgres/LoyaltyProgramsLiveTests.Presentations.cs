using System.Security.Cryptography;
using System.Text.Json;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Abstractions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Infrastructure.Loyalty;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Loyalty;
using CoffeePeek.Shops.Persistance.Ownership;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Moq;
using Npgsql;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

public sealed partial class LoyaltyProgramsLiveTests
{
    private readonly LoyaltyPresentationTokens presentationKeys = new(new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?> { ["Loyalty:PresentationKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) }).Build());
    private readonly LoyaltyInvitationTokens invitationKeys = new(new EphemeralDataProtectionProvider());

    private LoyaltyAccessStore Access(ShopsDbContext db)
    {
        var users = new Mock<IUserExistenceLookup>();
        users.Setup(x => x.ExistsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        return new(db, new LoyaltyShopAccess(db), invitationKeys, users.Object, clock);
    }

    private LoyaltyPresentationStore Qr(ShopsDbContext db) => new(db, Store(db), Access(db), presentationKeys, clock);

    private async Task<IssueLoyaltyPresentationCommand> JoinForQr(SetupData s, ShopsDbContext db)
    {
        var actor = Guid.NewGuid();
        var card = await Store(db).JoinAsync(new(actor, s.Program.ProgramId, Guid.NewGuid()), Ct);
        return new(actor, Guid.NewGuid(), card.MembershipId, "Accrual", null);
    }

    private async Task<LoyaltyCoupon> AddCoupon(SetupData s, ShopsDbContext db, IssueLoyaltyPresentationCommand issue)
    {
        var store = Store(db);
        var draft = await store.CreateCampaignAsync(new(s.Seed.Owner, s.Business.BusinessId, s.Program.ProgramId, Guid.NewGuid(), Terms(s)), Ct);
        await store.PublishCampaignAsync(new(s.Seed.Owner, s.Business.BusinessId, draft.CampaignId, Guid.NewGuid(), 0), Ct);
        var coupon = new LoyaltyCoupon(s.Business.BusinessId, issue.MembershipId, issue.ActorId, draft.CampaignId, null, null,
            draft.DrinkIds, draft.DiscountPercent, draft.ExpiresAtUtc, clock.Now);
        db.Add(coupon);
        await db.SaveChangesAsync(Ct);
        return coupon;
    }

    private async Task<LoyaltyOrder> InsertOrder(SetupData s, ShopsDbContext db, IssueLoyaltyPresentationCommand issue)
    {
        var order = new LoyaltyOrder(s.Business.BusinessId, Guid.NewGuid(), issue.MembershipId, s.Business.PointIds.Single(),
            s.Seed.Owner, new string('A', 64), clock.Now.AddMinutes(5), clock.Now);
        db.Add(order);
        if (issue.CouponId.HasValue) db.Entry(order).Property(x => x.SelectedCouponId).CurrentValue = issue.CouponId;
        await db.SaveChangesAsync(Ct);
        return order;
    }

    [Fact]
    public async Task PresentationReplayIsAccountScopedOpaqueAndExpiresAtExactlySixtySeconds()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var issue = await JoinForQr(s, db);
        var store = Qr(db);
        var code = await store.IssueAsync(issue, Ct);
        Assert.Equal(64, code.Token.Length);
        Assert.Equal(clock.Now.AddSeconds(60), code.ExpiresAt);
        var scan = new ResolveLoyaltyPresentationQuery(s.Seed.Owner, code.Token, s.Business.PointIds.Single());
        var row = await db.Set<LoyaltyPresentation>().AsNoTracking().SingleAsync(x => x.MembershipId == issue.MembershipId, Ct);
        Assert.DoesNotContain(code.Token, JsonSerializer.Serialize(row));
        Assert.DoesNotContain(code.Token, code.ToString() + scan);
        await Assert.ThrowsAsync<NotFoundException>(() => store.IssueAsync(issue with { ActorId = Guid.NewGuid() }, Ct));
        var conflict = await Assert.ThrowsAsync<ConflictException>(() => store.IssueAsync(issue with { Purpose = "Redeem", CouponId = Guid.NewGuid() }, Ct));
        Assert.Equal("IDEMPOTENCY_CONFLICT", conflict.ErrorCode);
        clock.Now = code.ExpiresAt.AddMilliseconds(-1);
        var retry = await store.IssueAsync(issue, Ct);
        Assert.Equal(code.Token, retry.Token);
        Assert.Equal(code.ExpiresAt, retry.ExpiresAt);
        Assert.Equal(issue.MembershipId, (await store.ResolveAsync(scan, Ct)).MembershipId);
        clock.Now = code.ExpiresAt;
        await Assert.ThrowsAsync<ValidationException>(() => store.ResolveAsync(scan, Ct));
        await Assert.ThrowsAsync<ValidationException>(() => store.IssueAsync(issue, Ct));
    }

    [Fact]
    public async Task PresentationRotationRevokesOldCodeAndConcurrentIssuanceReplaysOnlyTheSameRequest()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var issue = await JoinForQr(s, db);
        async Task<string> Issue()
        {
            await using var other = fixture.Context(false);
            return (await Qr(other).IssueAsync(issue, Ct)).Token;
        }
        var parallel = await Task.WhenAll(Issue(), Issue());
        Assert.Equal(parallel[0], parallel[1]);
        var scan = new ResolveLoyaltyPresentationQuery(s.Seed.Owner, parallel[0], s.Business.PointIds.Single());
        var next = await Qr(db).IssueAsync(issue with { RequestId = Guid.NewGuid() }, Ct);
        Assert.NotEqual(parallel[0], next.Token);
        await Assert.ThrowsAsync<ValidationException>(() => Qr(db).ResolveAsync(scan, Ct));
        await Assert.ThrowsAsync<ValidationException>(() => Qr(db).IssueAsync(issue, Ct));
        Assert.Equal("Accrual", (await Qr(db).ResolveAsync(scan with { Token = next.Token }, Ct)).Purpose);
    }

    [Fact]
    public async Task PresentationPurposeCouponAndPointAreBoundWithoutAnyFinancialMutation()
    {
        var s = await Setup();
        var other = await Setup();
        await using var db = fixture.Context(false);
        var issue = await JoinForQr(s, db);
        var coupon = await AddCoupon(s, db, issue);
        var store = Qr(db);
        await Assert.ThrowsAsync<ValidationException>(() => store.IssueAsync(issue with { CouponId = coupon.Id }, Ct));
        await Assert.ThrowsAsync<ValidationException>(() => store.IssueAsync(issue with { Purpose = "Redeem" }, Ct));
        var stranger = await JoinForQr(s, db);
        await Assert.ThrowsAsync<NotFoundException>(() => store.IssueAsync(stranger with { Purpose = "Redeem", CouponId = coupon.Id }, Ct));
        var code = await store.IssueAsync(issue, Ct);
        var scan = new ResolveLoyaltyPresentationQuery(s.Seed.Owner, code.Token, s.Business.PointIds.Single());
        Assert.Empty((await store.ResolveAsync(scan, Ct)).EligibleCoupons);
        await Assert.ThrowsAsync<ValidationException>(() => store.ResolveAsync(scan with { ActorId = other.Seed.Owner, PointId = other.Business.PointIds.Single() }, Ct));
        await Assert.ThrowsAsync<ForbiddenException>(() => store.ResolveAsync(scan with { ActorId = issue.ActorId }, Ct));
        var target = issue with { RequestId = Guid.NewGuid(), Purpose = "Redeem", CouponId = coupon.Id };
        scan = scan with { Token = (await store.IssueAsync(target, Ct)).Token };
        for (var i = 0; i < 2; i++)
        {
            var resolved = await store.ResolveAsync(scan, Ct);
            Assert.Equal(coupon.Id, Assert.Single(resolved.EligibleCoupons).CouponId);
            Assert.DoesNotContain(issue.ActorId.ToString(), JsonSerializer.Serialize(resolved));
        }
        Assert.Equal(LoyaltyCouponStatus.Available, (await db.Set<LoyaltyCoupon>().AsNoTracking().SingleAsync(x => x.Id == coupon.Id, Ct)).Status);
        Assert.False(await db.Set<LoyaltyOrder>().AnyAsync(x => x.MembershipId == issue.MembershipId, Ct));
        Assert.False(await db.Set<LoyaltyLedgerEntry>().AnyAsync(x => x.MembershipId == issue.MembershipId, Ct));
        db.Entry(coupon).Property(x => x.Status).CurrentValue = LoyaltyCouponStatus.Voided;
        await db.SaveChangesAsync(Ct);
        await Assert.ThrowsAsync<ConflictException>(() => store.ResolveAsync(scan, Ct));
    }

    [Fact]
    public async Task RevokedStaffCannotResolveOrReadOrdersAndPausedCardsStillAcceptIssuedCoupons()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var issue = await JoinForQr(s, db);
        var coupon = await AddCoupon(s, db, issue);
        var access = Access(db);
        var staff = Guid.NewGuid();
        var invite = await access.InviteAsync(new(s.Seed.Owner, s.Business.BusinessId, Guid.NewGuid(), staff, s.Business.PointIds, clock.Now.AddHours(1)), Ct);
        var grant = await access.AcceptAsync(new(staff, s.Business.BusinessId, invite.InvitationId, Guid.NewGuid(), invite.OneTimeToken!), Ct);
        var store = Qr(db);
        var scan = new ResolveLoyaltyPresentationQuery(staff, (await store.IssueAsync(issue, Ct)).Token, s.Business.PointIds.Single());
        Assert.True((await store.ResolveAsync(scan, Ct)).CanAccrue);
        await Store(db).PauseProgramAsync(new(s.Seed.Owner, s.Business.BusinessId, s.Program.ProgramId, Guid.NewGuid(), s.Program.Revision, true), Ct);
        await Assert.ThrowsAsync<ConflictException>(() => store.ResolveAsync(scan, Ct));
        var target = issue with { RequestId = Guid.NewGuid(), Purpose = "Redeem", CouponId = coupon.Id };
        scan = scan with { Token = (await store.IssueAsync(target, Ct)).Token };
        Assert.False((await store.ResolveAsync(scan, Ct)).CanAccrue);
        await access.RevokeAsync(new(s.Seed.Owner, s.Business.BusinessId, grant.GrantId, Guid.NewGuid(), grant.Revision), Ct);
        await Assert.ThrowsAsync<ForbiddenException>(() => store.ResolveAsync(scan, Ct));
        var order = await InsertOrder(s, db, issue);
        await Assert.ThrowsAsync<ForbiddenException>(() => store.OutcomeAsync(new(staff, order.Id, true), Ct));
    }

    [Fact]
    public async Task BindIsAtomicRollsBackAndCanNeverBindAnotherOrder()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var issue = await JoinForQr(s, db);
        var store = Qr(db);
        var scan = new ResolveLoyaltyPresentationQuery(s.Seed.Owner, (await store.IssueAsync(issue, Ct)).Token, s.Business.PointIds.Single());
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.BindAsync(scan, Guid.NewGuid(), "", Ct));
        await using (var tx = await db.Database.BeginTransactionAsync(Ct))
        {
            var lost = await InsertOrder(s, db, issue);
            await store.BindAsync(scan, lost.Id, lost.Fingerprint, Ct);
            await tx.RollbackAsync(Ct);
        }
        Assert.Equal("Accrual", (await store.ResolveAsync(scan, Ct)).Purpose);
        await using var fresh = fixture.Context(false);
        var order = await InsertOrder(s, fresh, issue);
        async Task Bind(Guid id, string hash)
        {
            await using var other = fixture.Context(false);
            await using var tx = await other.Database.BeginTransactionAsync(Ct);
            await Qr(other).BindAsync(scan, id, hash, Ct);
            await tx.CommitAsync(Ct);
        }
        await Task.WhenAll(Bind(order.Id, order.Fingerprint), Bind(order.Id, order.Fingerprint));
        await Assert.ThrowsAsync<ValidationException>(() => store.ResolveAsync(scan, Ct));
        await Assert.ThrowsAsync<ConflictException>(() => Bind(order.Id, new string('B', 64)));
        fresh.Entry(order).Property(x => x.State).CurrentValue = LoyaltyOrderState.Cancelled;
        await fresh.SaveChangesAsync(Ct);
        var second = await InsertOrder(s, fresh, issue);
        await Assert.ThrowsAsync<ValidationException>(() => Bind(second.Id, second.Fingerprint));
        clock.Now = clock.Now.AddMinutes(2);
        await Bind(order.Id, order.Fingerprint);
        Assert.Equal(order.Id, (await fresh.Set<LoyaltyPresentation>().AsNoTracking().SingleAsync(x => x.MembershipId == issue.MembershipId, Ct)).OrderId);
    }

    [Fact]
    public async Task OrderReadIsPrivateAndDerivesExpiryWithoutAWriteOrLeakingPrivateSnapshots()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var issue = await JoinForQr(s, db);
        var store = Qr(db);
        var order = await InsertOrder(s, db, issue);
        var query = new GetLoyaltyOrderQuery(issue.ActorId, order.Id, false);
        await Assert.ThrowsAsync<NotFoundException>(() => store.OutcomeAsync(query with { ActorId = Guid.NewGuid() }, Ct));
        await Assert.ThrowsAsync<ForbiddenException>(() => store.OutcomeAsync(query with { Work = true }, Ct));
        Assert.Equal("Reserved", (await store.OutcomeAsync(query, Ct)).State);
        clock.Now = order.ExpiresAtUtc;
        Assert.Equal("Expired", (await store.OutcomeAsync(query with { ActorId = s.Seed.Owner, Work = true }, Ct)).State);
        Assert.Equal(LoyaltyOrderState.Reserved, (await db.Set<LoyaltyOrder>().AsNoTracking().SingleAsync(x => x.Id == order.Id, Ct)).State);
        db.Entry(order).Property(x => x.State).CurrentValue = LoyaltyOrderState.Committed;
        db.Add(new LoyaltyOrderSnapshot(order.BusinessId, order.Id, JsonSerializer.Serialize(new
        {
            cardAfter = new { ruleVersionId = Guid.NewGuid(), progress = 2, threshold = 6 },
            notes = "private-reason", actor = s.Seed.Owner
        })));
        await db.SaveChangesAsync(Ct);
        var receipt = await store.OutcomeAsync(query, Ct);
        Assert.Equal("Committed", receipt.State);
        Assert.Equal(2, receipt.CardAfter!.Progress);
        Assert.DoesNotContain("private-reason", JsonSerializer.Serialize(receipt));
        Assert.DoesNotContain(s.Seed.Owner.ToString(), JsonSerializer.Serialize(receipt));
    }

    [Fact]
    public async Task MissingKeyFailsClosedAndNoValidShapeCanBypassAnIssuedToken()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var issue = await JoinForQr(s, db);
        var unavailable = new LoyaltyPresentationStore(db, Store(db), Access(db),
            new LoyaltyPresentationTokens(new ConfigurationBuilder().Build()), clock);
        await Assert.ThrowsAsync<ServiceUnavailableException>(() => unavailable.IssueAsync(issue, Ct));
        Assert.False(await db.Set<LoyaltyPresentation>().AnyAsync(x => x.MembershipId == issue.MembershipId, Ct));
        var qr = Qr(db);
        var issued = await qr.IssueAsync(issue, Ct);
        var scan = new ResolveLoyaltyPresentationQuery(s.Seed.Owner, new string('A', 64), s.Business.PointIds.Single());
        await Assert.ThrowsAsync<ValidationException>(() => qr.ResolveAsync(scan, Ct));
        var member = await db.Set<LoyaltyMembership>().SingleAsync(x => x.Id == issue.MembershipId, Ct);
        db.Entry(member).Property(x => x.Revision).CurrentValue += 1;
        await db.SaveChangesAsync(Ct);
        await Assert.ThrowsAsync<ValidationException>(() => qr.ResolveAsync(scan with { Token = issued.Token }, Ct));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RewardMustResolveAgainstItsOriginalCycleAndCannotBeBoundAsAccrual(bool original)
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var issue = await JoinForQr(s, db);
        var order = await InsertOrder(s, db, issue);
        db.Entry(order).Property(x => x.State).CurrentValue = LoyaltyOrderState.Committed;
        var member = await db.Set<LoyaltyMembership>().SingleAsync(x => x.Id == issue.MembershipId, Ct);
        var coupon = new LoyaltyCoupon(order.BusinessId, member.Id, issue.ActorId, null, order.Id, 1, [s.Seed.Drink],
            null, clock.Now.AddDays(1), clock.Now);
        var rules = new Dictionary<string, Guid> { [original ? "1" : "2"] = member.RuleVersionId };
        db.Add(new LoyaltyOrderSnapshot(order.BusinessId, order.Id, JsonSerializer.Serialize(new { rewardRulesByCycle = rules })));
        db.Add(coupon);
        await db.SaveChangesAsync(Ct);
        var qr = Qr(db);
        var request = issue with { Purpose = "Redeem", CouponId = coupon.Id };
        if (!original)
        {
            await Assert.ThrowsAsync<ConflictException>(() => qr.IssueAsync(request, Ct));
            return;
        }
        var issued = await qr.IssueAsync(request, Ct);
        var scan = new ResolveLoyaltyPresentationQuery(s.Seed.Owner, issued.Token, s.Business.PointIds.Single());
        Assert.Equal(coupon.Id, Assert.Single((await qr.ResolveAsync(scan, Ct)).EligibleCoupons).CouponId);
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var wrong = await InsertOrder(s, db, issue);
        await Assert.ThrowsAsync<ValidationException>(() => qr.BindAsync(scan, wrong.Id, wrong.Fingerprint, Ct));
        await tx.RollbackAsync(Ct);
        Assert.Equal("Redeem", (await qr.ResolveAsync(scan, Ct)).Purpose);
    }

    [Fact]
    public async Task PresentationDownRefusesToDestroyReceipts()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        await Qr(db).IssueAsync(await JoinForQr(s, db), Ct);
        const string current = "20261214100300_AddLoyaltyPresentations";
        var script = db.GetService<IMigrator>().GenerateScript(current, "20261214100200_AddLoyaltyPrograms", MigrationsSqlGenerationOptions.NoTransactions);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(script, Ct));
        Assert.Contains("Loyalty presentation data exists", ex.MessageText);
    }
}
