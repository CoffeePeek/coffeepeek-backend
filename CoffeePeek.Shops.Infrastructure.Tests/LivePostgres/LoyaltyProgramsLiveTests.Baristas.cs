using System.Net;
using System.Net.Http.Json;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Domain.Aggregates.OwnershipAggregate;
using CoffeePeek.Shops.Infrastructure.Loyalty;
using CoffeePeek.Shops.Persistance.Loyalty;
using CoffeePeek.Shops.Persistance.Ownership;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

public sealed partial class LoyaltyProgramsLiveTests
{
    private readonly HashSet<Guid> people = [];
    private readonly LoyaltyInvitationTokens invitationTokens = new(new EphemeralDataProtectionProvider());

    private Guid Person()
    {
        var id = Guid.NewGuid();
        people.Add(id);
        return id;
    }

    private async Task<T> Baristas<T>(Func<LoyaltyBaristaStore, Task<T>> action)
    {
        await using var db = fixture.Context(false);
        return await action(new(db, Store(db), new LoyaltyShopAccess(db), new LoyaltyShopDirectory(db), new LoyaltyProfiles(people), invitationTokens, clock));
    }

    private Task<LoyaltyBaristaDto> Add(SetupData s, Guid user) =>
        Baristas(x => x.AddAsync(new(s.Seed.Owner, s.Seed.Shop.Id, LoyaltyProfiles.Name(user)), Ct));
    private Task<LoyaltyBaristaDto[]> BaristaList(SetupData s) => Baristas(x => x.ListAsync(new(s.Seed.Owner, s.Seed.Shop.Id), Ct));
    private Task<LoyaltyBaristaDto[]> Remove(SetupData s, Guid id) => Baristas(x => x.RemoveAsync(new(s.Seed.Owner, s.Seed.Shop.Id, id), Ct));
    private Task<LoyaltyWorkInvitationDto[]> Waiting(Guid user) => Baristas(x => x.InvitationsAsync(new(user), Ct));
    private Task<LoyaltyWorkInvitationDto[]> Answer(Guid user, Guid id, bool accept = true) => Baristas(x => x.AnswerAsync(new(user, id, accept), Ct));

    [Fact]
    public async Task InvitedBaristaAcceptsShowsTheQrAndLosesItTheMomentTheOwnerRemovesAccess()
    {
        var s = await Setup(); Guid barista = Person(), guest = Person();
        var invited = await Baristas(x => x.AddAsync(new(s.Seed.Owner, s.Seed.Shop.Id, $" @{LoyaltyProfiles.Name(barista)} "), Ct));
        Assert.Equal((LoyaltyBaristaStatus.Invited, LoyaltyProfiles.Name(barista)), (invited.Status, invited.UserName));
        await Fails<ForbiddenException>("WORK_ACCESS_REVOKED", () => Phone(s, barista));
        Assert.Equal((invited.Id, s.Seed.Shop.Name), (Assert.Single(await Waiting(barista)).InvitationId, (await Waiting(barista))[0].ShopName));

        Assert.Empty(await Answer(barista, invited.Id));
        Assert.Empty(await Answer(barista, invited.Id));
        var active = Assert.Single(await BaristaList(s));
        Assert.Equal((invited.Id, LoyaltyBaristaStatus.Active, null), (active.Id, active.Status, active.ExpiresAtUtc));

        var code = await Phone(s, barista);
        Assert.Equal(LoyaltyVisitStatus.Ready, (await Scan(s, guest, code)).Status);
        Assert.Empty(await Remove(s, active.Id));
        Assert.Empty(await Remove(s, active.Id));
        await Fails<ValidationException>("INVALID_QR", () => Scan(s, guest, code));
        await Fails<ForbiddenException>("WORK_ACCESS_REVOKED", () => Phone(s, barista));
        await Fails<ConflictException>("INVITATION_UNAVAILABLE", () => Answer(barista, active.Id));

        Assert.NotEqual(active.Id, (await Add(s, barista)).Id);
    }

    [Fact]
    public async Task InvitationWorksWhileTheClockIsRunning()
    {
        var s = await Setup(); var barista = Person();
        clock.Step = TimeSpan.FromMilliseconds(1);
        var first = await Add(s, barista);
        clock.Now = clock.Now.AddDays(8);
        var renewed = await Add(s, barista);
        Assert.NotEqual(first.Id, renewed.Id);
        await Answer(barista, renewed.Id);
        await Phone(s, barista);
        Assert.Empty(await Remove(s, renewed.Id));
    }

    [Fact]
    public async Task BaristaSeesNeitherSettingsNorJournalNorOtherBaristas()
    {
        var s = await Setup(); var barista = Person();
        await Answer(barista, (await Add(s, barista)).Id);
        await Fails<NotFoundException>("RESOURCE_NOT_FOUND", () => Baristas(x => x.ListAsync(new(barista, s.Seed.Shop.Id), Ct)));
        await Fails<NotFoundException>("RESOURCE_NOT_FOUND", () => Baristas(x => x.AddAsync(new(barista, s.Seed.Shop.Id, "someone"), Ct)));
        await Fails<NotFoundException>("RESOURCE_NOT_FOUND", () => Baristas(x => x.RemoveAsync(new(barista, s.Seed.Shop.Id, Guid.NewGuid()), Ct)));
        await Fails<NotFoundException>("RESOURCE_NOT_FOUND", () => Visit(x => x.JournalAsync(new(barista, s.Seed.Shop.Id, null, null, 50), Ct)));
        await Fails<NotFoundException>("RESOURCE_NOT_FOUND", () => Visit(x => x.PrintedQrAsync(new(barista, s.Seed.Shop.Id), Ct)));
        await using var db = fixture.Context(false);
        await Assert.ThrowsAsync<NotFoundException>(() => Store(db).GetOwnerProgramAsync(new(barista, s.Business.BusinessId, s.Program.ProgramId), Ct));
    }

    [Fact]
    public async Task InvitationBelongsToOneAccountAndEndsAfterDeclineExpiryOrRemoval()
    {
        var s = await Setup(); Guid barista = Person(), stranger = Person();
        var first = await Add(s, barista);
        Assert.Equal(first.Id, (await Add(s, barista)).Id);
        await Fails<NotFoundException>("RESOURCE_NOT_FOUND", () => Answer(stranger, first.Id));
        Assert.Empty(await Waiting(stranger));

        Assert.Empty(await Answer(barista, first.Id, false));
        Assert.Empty(await BaristaList(s));
        await Fails<ConflictException>("INVITATION_UNAVAILABLE", () => Answer(barista, first.Id));

        var second = await Add(s, barista);
        clock.Now = clock.Now.AddDays(7);
        Assert.Empty(await Waiting(barista));
        Assert.Equal(LoyaltyBaristaStatus.Expired, Assert.Single(await BaristaList(s)).Status);
        await Fails<ConflictException>("INVITATION_UNAVAILABLE", () => Answer(barista, second.Id));

        var third = await Add(s, barista);
        Assert.Equal((third.Id, LoyaltyBaristaStatus.Invited), (Assert.Single(await BaristaList(s)).Id, third.Status));
        Assert.Empty(await Remove(s, third.Id));
        await Fails<ConflictException>("INVITATION_UNAVAILABLE", () => Answer(barista, third.Id));
        await Fails<NotFoundException>("RESOURCE_NOT_FOUND", () => Remove(s, Guid.NewGuid()));
    }

    [Fact]
    public async Task AddingRejectsUnknownPeopleTheOwnerAndACafeWithoutAProgram()
    {
        var s = await Setup(); people.Add(s.Seed.Owner); var barista = Person();
        await Fails<NotFoundException>("USER_NOT_FOUND", () => Baristas(x => x.AddAsync(new(s.Seed.Owner, s.Seed.Shop.Id, "nobody"), Ct)));
        await Fails<ValidationException>("INVALID_REQUEST", () => Baristas(x => x.AddAsync(new(s.Seed.Owner, s.Seed.Shop.Id, " @ "), Ct)));
        await Fails<ValidationException>("OWN_ACCOUNT", () => Add(s, s.Seed.Owner));
        var bare = await Seed();
        await Fails<NotFoundException>("RESOURCE_NOT_FOUND", () =>
            Baristas(x => x.AddAsync(new(bare.Owner, bare.Shop.Id, LoyaltyProfiles.Name(barista)), Ct)));
    }

    [Fact]
    public async Task AcceptingAndRemovingAtTheSameMomentNeverLeavesAccess()
    {
        var s = await Setup();
        for (var round = 0; round < 5; round++)
        {
            var barista = Person(); var invited = await Add(s, barista);
            async Task Accept()
            {
                try { await Answer(barista, invited.Id); }
                catch (ConflictException) { /* The removal came first. */ }
            }
            await Task.WhenAll(Accept(), Accept(), Remove(s, invited.Id));
            Assert.Empty(await BaristaList(s));
            await Fails<ForbiddenException>("WORK_ACCESS_REVOKED", () => Phone(s, barista));
        }
    }

    [Fact]
    public async Task NewOwnerMakesOldInvitationsAndAccessUseless()
    {
        var s = await Setup(); Guid barista = Person(), waiting = Person(), next = Guid.NewGuid();
        await Answer(barista, (await Add(s, barista)).Id);
        var pending = await Add(s, waiting);
        await using (var db = fixture.Context(false))
        {
            var shop = await db.Shops.SingleAsync(x => x.Id == s.Seed.Shop.Id, Ct); shop.AssignOwner(next); shop.AdvanceProfileRevision();
            db.Add(BusinessOwnershipChange.Create(BusinessType.CoffeeShop, shop.Id, s.Seed.Owner, next, Guid.NewGuid(), "Synthetic transfer"));
            await db.SaveChangesAsync(Ct);
        }
        Assert.Empty(await Waiting(waiting));
        await Fails<ConflictException>("INVITATION_UNAVAILABLE", () => Answer(waiting, pending.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => Phone(s, barista));
    }

    [Fact]
    public async Task BaristaSeesTheResultOfTheirOwnQrWithoutTheGuest()
    {
        var s = await Setup(); Guid barista = Person(), guest = Person(), other = Person();
        await Answer(barista, (await Add(s, barista)).Id);
        Task<LoyaltyShownVisitDto[]> Shown(Guid actor) => Visit(x => x.ShownVisitsAsync(new(actor, s.Seed.Shop.Id), Ct));
        async Task ConfirmWith(string code, Guid user)
        {
            var scan = await Scan(s, user, code);
            await Confirm(new(user, Guid.NewGuid(), s.Seed.Shop.Id, s.Seed.Drink, scan.VisitToken!));
        }

        for (var i = 0; i < 6; i++)
        {
            await ConfirmWith(await Phone(s, barista), guest);
            var shown = Assert.Single(await Shown(barista));
            Assert.Equal((LoyaltyVisitResult.Stamp, i + 1, 6, s.Seed.Drink), (shown.Result, shown.Stamps, shown.StampsNeeded, shown.Drink.DrinkId));
            clock.Now = clock.Now.AddHours(3);
        }
        await ConfirmWith(await Phone(s, barista), guest);
        clock.Now = clock.Now.AddSeconds(1);
        await ConfirmWith(await Phone(s, barista), other);
        await ConfirmWith(await Printed(s), Person());
        Assert.Equal([(LoyaltyVisitResult.Stamp, 1), (LoyaltyVisitResult.Benefit, 0)], (await Shown(barista)).Select(x => (x.Result, x.Stamps)));
        Assert.Empty(await Shown(s.Seed.Owner));
        await Fails<ForbiddenException>("WORK_ACCESS_REVOKED", () => Shown(guest));
    }

    [Fact]
    public async Task DeletedAccountLeavesTheCafeItsCountsButNoTraceOfThePerson()
    {
        var s = await Setup(); Guid barista = Person(), waiting = Person(), guest = Person();
        await Answer(barista, (await Add(s, barista)).Id);
        await Add(s, waiting);
        var scan = await Scan(s, guest, await Phone(s, barista));
        await Confirm(new(guest, Guid.NewGuid(), s.Seed.Shop.Id, s.Seed.Drink, scan.VisitToken!));
        var before = Assert.Single((await Visit(x => x.JournalAsync(new(s.Seed.Owner, s.Seed.Shop.Id, null, null, 50), Ct))).Items);

        await using var db = fixture.Context(false);
        foreach (var person in new[] { guest, barista, waiting })
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            await new LoyaltyPrivacyStore(db, clock).ForgetPersonAsync(person, Ct);
            await tx.CommitAsync(Ct);
        }

        Assert.Equal(before, Assert.Single((await Visit(x => x.JournalAsync(new(s.Seed.Owner, s.Seed.Shop.Id, null, null, 50), Ct))).Items));
        Assert.Equal(0, (await Scan(s, guest, await Printed(s))).Stamps);
        Assert.Empty(await BaristaList(s));
        Assert.Empty(await Waiting(waiting));
        await Fails<ForbiddenException>("WORK_ACCESS_REVOKED", () => Phone(s, barista));
        Guid[] gone = [guest, barista, waiting];
        Assert.False(await db.Set<LoyaltyMembership>().AnyAsync(x => gone.Contains(x.UserId), Ct));
        Assert.False(await db.Set<LoyaltyLedgerEntry>().AnyAsync(x => gone.Contains(x.ActorId), Ct));
        Assert.False(await db.Set<LoyaltyVisit>().AnyAsync(x => x.ShownByUserId != null && gone.Contains(x.ShownByUserId.Value), Ct));
        Assert.False(await db.Set<LoyaltyStaffInvitation>().AnyAsync(x => gone.Contains(x.RecipientUserId), Ct));
        Assert.False(await db.Set<LoyaltyStaffGrant>().AnyAsync(x => gone.Contains(x.UserId), Ct));
        Assert.False(await db.Set<LoyaltyOperationReceipt>().AnyAsync(x => gone.Contains(x.ActorId), Ct));
    }

    [Fact]
    public async Task DeletedOwnerIsForgottenAsTheOneWhoInvitedRemovedAndCancelled()
    {
        var s = await Setup(); Guid barista = Person(), guest = Person(), owner = s.Seed.Owner;
        var invited = await Add(s, barista);
        await Answer(barista, invited.Id);
        var scan = await Scan(s, guest, await Phone(s, barista));
        await Confirm(new(guest, Guid.NewGuid(), s.Seed.Shop.Id, s.Seed.Drink, scan.VisitToken!));
        var visit = Assert.Single((await Visit(x => x.JournalAsync(new(owner, s.Seed.Shop.Id, null, null, 50), Ct))).Items);
        await Visit(x => x.CancelStampAsync(new(owner, s.Seed.Shop.Id, visit.VisitId, "Mistake"), Ct));
        await Remove(s, invited.Id);

        await using var db = fixture.Context(false);
        await using (var tx = await db.Database.BeginTransactionAsync(Ct))
        {
            await new LoyaltyPrivacyStore(db, clock).ForgetPersonAsync(owner, Ct);
            await tx.CommitAsync(Ct);
        }

        Assert.False(await db.Set<LoyaltyStaffInvitation>().AnyAsync(x => x.CreatorUserId == owner, Ct));
        Assert.False(await db.Set<LoyaltyStaffGrant>().AnyAsync(x => x.RevokedByUserId == owner, Ct));
        Assert.False(await db.Set<LoyaltyLedgerEntry>().AnyAsync(x => x.ActorId == owner, Ct));
    }

    [Fact]
    public async Task BaristaAccessThroughRealGatewayAndGeneratedHandlers()
    {
        var s = await Setup(); Guid barista = Guid.NewGuid(), guest = Guid.NewGuid(); var shopId = s.Seed.Shop.Id;
        await using var host = await LoyaltyFixtureHost.StartAsync(fixture, clock, new HashSet<Guid> { s.Seed.Owner, barista, guest }, Ct);
        using var owner = host.Client(s.Seed.Owner); using var staff = host.Client(barista);
        var root = $"{Api}/owner/shops/{shopId}/baristas";
        var added = await LoyaltyFixtureHost.DataAsync(owner, root, new { userName = LoyaltyProfiles.Name(barista) }, Ct);
        Assert.Equal("Invited", added.GetProperty("status").GetString());
        var invitation = Assert.Single((await LoyaltyFixtureHost.DataAsync(staff, $"{Api}/work/invitations", null, Ct)).EnumerateArray());
        var id = invitation.GetProperty("invitationId").GetGuid();
        Assert.Empty((await LoyaltyFixtureHost.DataAsync(staff, $"{Api}/work/invitations/{id}/accept", new { }, Ct)).EnumerateArray());
        Assert.Equal("Active", Assert.Single((await LoyaltyFixtureHost.DataAsync(owner, root, null, Ct)).EnumerateArray()).GetProperty("status").GetString());
        Assert.Single((await LoyaltyFixtureHost.DataAsync(staff, $"{Api}/work/access", null, Ct)).EnumerateArray());
        await LoyaltyFixtureHost.DataAsync(staff, $"{Api}/work/shops/{shopId}/qr", null, Ct);
        Assert.Empty((await LoyaltyFixtureHost.DataAsync(staff, $"{Api}/work/shops/{shopId}/shown-visits", null, Ct)).EnumerateArray());
        using var denied = await staff.GetAsync(root, Ct);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.Empty((await LoyaltyFixtureHost.DataAsync(owner, $"{root}/{id}/remove", new { }, Ct)).EnumerateArray());
        using var revoked = await staff.GetAsync($"{Api}/work/shops/{shopId}/qr", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
        // Mobile clients send an empty POST body.
        var again = await LoyaltyFixtureHost.DataAsync(owner, root, new { userName = LoyaltyProfiles.Name(barista) }, Ct);
        using var declined = await staff.PostAsync($"{Api}/work/invitations/{again.GetProperty("id").GetGuid()}/decline", null, Ct);
        Assert.Equal(HttpStatusCode.OK, declined.StatusCode);
    }
}
