using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Abstractions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Domain.Aggregates.OwnershipAggregate;
using CoffeePeek.Shops.Infrastructure.Loyalty;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Loyalty;
using CoffeePeek.Shops.Persistance.Ownership;
using CoffeePeek.Testing;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Moq;
using Npgsql;
namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class LoyaltyStaffAccessLiveTests : IClassFixture<ShopsLiveDatabase>
{
    private readonly ShopsLiveDatabase fixture;
    private readonly ILoyaltyInvitationTokens tokens = new LoyaltyInvitationTokens(new EphemeralDataProtectionProvider());
    private readonly Clock clock = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    public LoyaltyStaffAccessLiveTests(ShopsLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }
    [Fact]
    public async Task StaffWithoutOwnershipGetsOnlyInvitedPointAndNoOwnerCapabilities()
    {
        var seed = await Seed();
        var invite = await Invite(seed);
        await using var db = fixture.Context(false);
        var store = Store(db);
        var grant = await store.AcceptAsync(Accept(seed, invite), Ct);
        var access = Assert.Single(await store.GetWorkAccessAsync(seed.Staff, Ct));
        Assert.Equal(seed.Point.Id, access.PointId);
        Assert.Equal(grant.GrantId, access.GrantId);
        Assert.Equal("Staff", access.Role);
        Assert.Equal(new[] { "quote", "confirm" }, access.Capabilities);
        Assert.Null(await db.Shops.Where(x => x.Id == seed.Shop.Id).Select(x => x.OwnerUserId == seed.Staff ? x.OwnerUserId : null).SingleAsync(Ct));
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        await store.RequirePointAsync(seed.Staff, seed.Business.Id, seed.Point.Id, Ct);
        await Assert.ThrowsAsync<ForbiddenException>(() => store.RequirePointAsync(seed.Staff, seed.Business.Id, seed.OtherPoint.Id, Ct));
    }
    [Fact]
    public async Task RecipientTokenExpiryAndSupersessionAreEnforced()
    {
        var seed = await Seed(); var first = await Invite(seed);
        await using (var db = fixture.Context(false))
        {
            var store = Store(db);
            await Assert.ThrowsAsync<NotFoundException>(() => store.AcceptAsync(Accept(seed, first) with { ActorId = Guid.NewGuid() }, Ct));
            await Assert.ThrowsAsync<NotFoundException>(() => store.AcceptAsync(Accept(seed, first) with { OneTimeToken = new string('0', 64) }, Ct));
        }
        var replacement = await Invite(seed);
        await using (var db = fixture.Context(false))
            await Assert.ThrowsAsync<ConflictException>(() => Store(db).AcceptAsync(Accept(seed, first), Ct));
        clock.Now = clock.Now.AddDays(2);
        await using (var db = fixture.Context(false))
            await Assert.ThrowsAsync<ConflictException>(() => Store(db).AcceptAsync(Accept(seed, replacement), Ct));
    }
    [Fact]
    public async Task InviteReplayIsFingerprintBoundAndNeverStoresPlaintextToken()
    {
        var seed = await Seed(); var command = InviteCommand(seed);
        await using var db = fixture.Context(false); var store = Store(db);
        var first = await store.InviteAsync(command, Ct);
        var replay = await store.InviteAsync(command, Ct);
        Assert.Equal(first.InvitationId, replay.InvitationId);
        Assert.Equal(first.OneTimeToken, replay.OneTimeToken);
        var row = await db.Set<LoyaltyStaffInvitation>().SingleAsync(x => x.Id == first.InvitationId, Ct);
        Assert.NotEqual(first.OneTimeToken, row.ProtectedToken);
        Assert.NotEqual(first.OneTimeToken, row.TokenHash);
        await Assert.ThrowsAsync<ConflictException>(() => store.InviteAsync(command with { PointIds = [seed.OtherPoint.Id] }, Ct));
        Assert.Single(await db.Set<LoyaltyStaffInvitation>().Where(x => x.BusinessId == seed.Business.Id).ToArrayAsync(Ct));
    }
    [Fact]
    public async Task SameAcceptRequestReplaysButAnotherRequestCannotConsumeAgainAndRevokeBlocksReplay()
    {
        var seed = await Seed(); var invite = await Invite(seed); var command = Accept(seed, invite);
        LoyaltyGrantDto grant;
        await using (var db = fixture.Context(false))
        {
            var store = Store(db); grant = await store.AcceptAsync(command, Ct);
            Assert.Equal(grant.GrantId, (await store.AcceptAsync(command, Ct)).GrantId);
            await Assert.ThrowsAsync<ConflictException>(() => store.AcceptAsync(command with { RequestId = Guid.NewGuid() }, Ct));
        }
        var revoke = new RevokeLoyaltyGrantCommand(seed.Owner, seed.Business.Id, grant.GrantId, Guid.NewGuid(), 0);
        await using (var db = fixture.Context(false))
        {
            var store = Store(db); var revoked = await store.RevokeAsync(revoke, Ct);
            Assert.False(revoked.IsActive);
            Assert.Equal(1, (await store.RevokeAsync(revoke, Ct)).Revision);
        }
        await using (var db = fixture.Context(false))
        {
            var store = Store(db);
            Assert.Empty(await store.GetWorkAccessAsync(seed.Staff, Ct));
            await Assert.ThrowsAsync<ForbiddenException>(() => store.AcceptAsync(command, Ct));
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            await Assert.ThrowsAsync<ForbiddenException>(() => store.RequirePointAsync(seed.Staff, seed.Business.Id, seed.Point.Id, Ct));
        }
    }
    [Fact]
    public async Task ConcurrentAcceptanceCreatesExactlyOneGrant()
    {
        var seed = await Seed(); var invite = await Invite(seed);
        async Task<bool> TryAccept()
        {
            await using var db = fixture.Context(false);
            try { await Store(db).AcceptAsync(Accept(seed, invite), Ct); return true; }
            catch (ConflictException) { return false; }
        }
        var results = await Task.WhenAll(TryAccept(), TryAccept());
        Assert.Single(results.Where(x => x));
        await using var verify = fixture.Context(false);
        Assert.Single(await verify.Set<LoyaltyStaffGrant>().Where(x => x.BusinessId == seed.Business.Id).ToArrayAsync(Ct));
    }
    [Fact]
    public async Task OwnershipTransferAndTransferBackDoNotReviveStaffRights()
    {
        var seed = await Seed(); var invite = await Invite(seed);
        await using (var db = fixture.Context(false)) await Store(db).AcceptAsync(Accept(seed, invite), Ct);
        var next = Guid.NewGuid();
        await ChangeOwner(seed, seed.Owner, next);
        await using (var db = fixture.Context(false))
        {
            Assert.Empty(await Store(db).GetWorkAccessAsync(seed.Staff, Ct));
            Assert.DoesNotContain(await Store(db).GetWorkAccessAsync(seed.Owner, Ct), x => x.PointId == seed.Point.Id);
        }
        await ChangeOwner(seed, next, seed.Owner);
        await using (var db = fixture.Context(false))
        {
            Assert.Empty(await Store(db).GetWorkAccessAsync(seed.Staff, Ct));
            await Assert.ThrowsAsync<ForbiddenException>(() => Store(db).InviteAsync(InviteCommand(seed), Ct));
        }
    }
    [Fact]
    public async Task ForeignPointAndNonOwnerCannotInviteOrRevoke()
    {
        var seed = await Seed(); var foreign = await Seed();
        await using var db = fixture.Context(false); var store = Store(db);
        await Assert.ThrowsAsync<NotFoundException>(() => store.InviteAsync(InviteCommand(seed) with { PointIds = [foreign.Point.Id] }, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => store.InviteAsync(InviteCommand(seed) with { ActorId = seed.Staff }, Ct));
        var invite = await store.InviteAsync(InviteCommand(seed), Ct);
        var grant = await store.AcceptAsync(Accept(seed, invite), Ct);
        await Assert.ThrowsAsync<NotFoundException>(() => store.RevokeAsync(new(seed.Staff, seed.Business.Id, grant.GrantId, Guid.NewGuid(), 0), Ct));
    }
    [Fact]
    public async Task AuthorizationLocksSerializeRevocationAndRequireMutationTransaction()
    {
        var seed = await Seed(); var invite = await Invite(seed); LoyaltyGrantDto grant;
        await using (var db = fixture.Context(false)) grant = await Store(db).AcceptAsync(Accept(seed, invite), Ct);
        await using var work = fixture.Context(false); var store = Store(work);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.RequirePointAsync(seed.Staff, seed.Business.Id, seed.Point.Id, Ct));
        await using (var tx = await work.Database.BeginTransactionAsync(Ct))
        {
            await store.RequirePointAsync(seed.Staff, seed.Business.Id, seed.Point.Id, Ct);
            await using var blocked = fixture.Context(false);
            await blocked.Database.OpenConnectionAsync(Ct);
            await blocked.Database.ExecuteSqlRawAsync("SET lock_timeout = '150ms'", Ct);
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => Store(blocked).RevokeAsync(new(seed.Owner, seed.Business.Id, grant.GrantId, Guid.NewGuid(), 0), Ct));
            Assert.Equal(PostgresErrorCodes.LockNotAvailable, Assert.IsType<PostgresException>(failure.InnerException).SqlState);
            await tx.CommitAsync(Ct);
        }
        await using var revoke = fixture.Context(false);
        Assert.False((await Store(revoke).RevokeAsync(new(seed.Owner, seed.Business.Id, grant.GrantId, Guid.NewGuid(), 0), Ct)).IsActive);
    }
    [Fact]
    public async Task OwnerCanListStaffWithoutTokensButEmployeeCannotAdministerThem()
    {
        var seed = await Seed(); var invite = await Invite(seed);
        await using var db = fixture.Context(false); var store = Store(db);
        var grant = await store.AcceptAsync(Accept(seed, invite), Ct);
        var list = await store.GetStaffAsync(seed.Owner, seed.Business.Id, Ct);
        Assert.Equal(grant.GrantId, Assert.Single(list.Grants).GrantId);
        Assert.NotNull(Assert.Single(list.Invitations).AcceptedAtUtc);
        await Assert.ThrowsAsync<NotFoundException>(() => store.GetStaffAsync(seed.Staff, seed.Business.Id, Ct));
    }
    [Fact]
    public async Task RequestIdsCannotBeReboundToAnotherAcceptedInvitationOrRevocation()
    {
        var seed = await Seed(); var first = await Invite(seed); var accept = Accept(seed, first);
        var revokeId = Guid.NewGuid();
        await using (var db = fixture.Context(false))
        {
            var store = Store(db); var grant = await store.AcceptAsync(accept, Ct);
            await store.RevokeAsync(new(seed.Owner, seed.Business.Id, grant.GrantId, revokeId, 0), Ct);
        }
        var next = await Invite(seed);
        await using (var db = fixture.Context(false))
        {
            var store = Store(db);
            await Assert.ThrowsAsync<ConflictException>(() => store.AcceptAsync(Accept(seed, next) with { RequestId = accept.RequestId }, Ct));
            var grant = await store.AcceptAsync(Accept(seed, next), Ct);
            await Assert.ThrowsAsync<ConflictException>(() => store.RevokeAsync(new(seed.Owner, seed.Business.Id, grant.GrantId, revokeId, 0), Ct));
        }
    }
    [Fact]
    public async Task StaffMigrationRefusesPopulatedRollbackAndRetainsInvitation()
    {
        var seed = await Seed(); var invite = await Invite(seed);
        await using var db = fixture.Context(false);
        var latest = (await db.Database.GetAppliedMigrationsAsync(Ct)).Last();
        var script = db.GetService<IMigrator>().GenerateScript(latest, "20261212141522_AddLoyaltyFoundation", MigrationsSqlGenerationOptions.NoTransactions);
        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(script, Ct));
        Assert.Contains("Loyalty staff access data exists", error.MessageText);
        Assert.True(await db.Set<LoyaltyStaffInvitation>().AnyAsync(x => x.Id == invite.InvitationId, Ct));
        Assert.Contains(latest, await db.Database.GetAppliedMigrationsAsync(Ct));
        Assert.False(db.Database.HasPendingModelChanges());
    }
    [Fact]
    public async Task DatabaseRejectsForeignPointAndWrongGrantRecipientEvenOutsideStore()
    {
        var seed = await Seed(); var foreign = await Seed(); var invite = await Invite(seed);
        await using var db = fixture.Context(false); var store = Store(db);
        var grant = await store.AcceptAsync(Accept(seed, invite), Ct);
        db.Add(new LoyaltyGrantPoint(seed.Business.Id, grant.GrantId, foreign.Point.Id));
        var pointError = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, Assert.IsType<PostgresException>(pointError.InnerException).SqlState);
        db.ChangeTracker.Clear();
        var pending = await store.InviteAsync(InviteCommand(seed with { Staff = Guid.NewGuid() }), Ct);
        db.Add(new LoyaltyStaffGrant(seed.Business.Id, pending.InvitationId, Guid.NewGuid(), clock.Now));
        var recipientError = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, Assert.IsType<PostgresException>(recipientError.InnerException).SqlState);
    }
    private LoyaltyAccessStore Store(ShopsDbContext db)
    {
        var users = new Mock<IUserExistenceLookup>();
        users.Setup(x => x.ExistsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        return new(db, new LoyaltyShopAccess(db), tokens, users.Object, clock);
    }
    private async Task<SeedData> Seed()
    {
        await using var db = fixture.Context(false); var owner = Guid.NewGuid();
        var city = new City("Loyalty access test");
        var shop = ShopsLiveDatabase.NewShop("Loyalty access", city.Id); shop.AssignOwner(owner);
        var otherShop = ShopsLiveDatabase.NewShop("Loyalty other", city.Id); otherShop.AssignOwner(owner);
        var business = new LoyaltyBusiness(owner, "Synthetic", clock.Now);
        var point = new LoyaltyPoint(business.Id, shop.Id, 0, clock.Now);
        var otherPoint = new LoyaltyPoint(business.Id, otherShop.Id, 0, clock.Now);
        db.AddRange(city, shop, otherShop, business, point, otherPoint); await db.SaveChangesAsync(Ct);
        return new(owner, Guid.NewGuid(), business, shop, point, otherPoint);
    }
    private async Task ChangeOwner(SeedData seed, Guid before, Guid after)
    {
        await using var db = fixture.Context(false);
        var shop = await db.Shops.SingleAsync(x => x.Id == seed.Shop.Id, Ct); shop.AssignOwner(after); shop.AdvanceProfileRevision();
        db.Add(BusinessOwnershipChange.Create(BusinessType.CoffeeShop, shop.Id, before, after, Guid.NewGuid(), "Synthetic transfer"));
        await db.SaveChangesAsync(Ct);
    }
    private InviteLoyaltyStaffCommand InviteCommand(SeedData seed) => new(seed.Owner, seed.Business.Id, Guid.NewGuid(), seed.Staff, [seed.Point.Id], clock.Now.AddDays(1));
    private async Task<LoyaltyInvitationDto> Invite(SeedData seed)
    {
        await using var db = fixture.Context(false); return await Store(db).InviteAsync(InviteCommand(seed), Ct);
    }
    private static AcceptLoyaltyInvitationCommand Accept(SeedData seed, LoyaltyInvitationDto invite) =>
        new(seed.Staff, seed.Business.Id, invite.InvitationId, Guid.NewGuid(), invite.OneTimeToken!);
    private sealed record SeedData(Guid Owner, Guid Staff, LoyaltyBusiness Business, CoffeeShop Shop, LoyaltyPoint Point, LoyaltyPoint OtherPoint);
    private sealed class Clock : TimeProvider
    {
        public DateTime Now { get; set; } = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);
        public override DateTimeOffset GetUtcNow() => new(Now);
    }
}
