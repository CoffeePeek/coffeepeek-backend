using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Loyalty;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

/// <summary>A loyalty request accepted before the account was deleted leaves no trace of the person, whichever side commits first.</summary>
public sealed partial class LoyaltyProgramsLiveTests
{
    public static TheoryData<string, string> DeletionRaces => new()
    {
        { "join", "ACCOUNT_DELETED" }, { "visit", "ACCOUNT_DELETED" }, { "invite", "ACCOUNT_DELETED" },
        { "accept", "ACCOUNT_DELETED" }, { "campaign", "ACCOUNT_DELETED" }, { "shown", "INVALID_QR" }
    };

    [Theory, MemberData(nameof(DeletionRaces))]
    public async Task LoyaltyWriteThatWaitsForAccountCleanup_IsRejectedAndLeavesNothing(string area, string error)
    {
        var s = await Setup();
        var (person, write) = await DeletionRace(s, area);
        await using var cleaner = fixture.Context(false);
        await using var cleaning = await cleaner.Database.BeginTransactionAsync(Ct);
        await new LoyaltyPrivacyStore(cleaner, clock).ForgetPersonAsync(person, Ct);

        var writing = write();
        await LivePostgresServer.WaitForAdvisoryWaitersAsync(fixture.ConnectionString, await PersonLockKey(person), 1, Ct);
        await cleaning.CommitAsync(Ct);

        Assert.Equal(error, (await Assert.ThrowsAnyAsync<BaseException>(() => writing)).ErrorCode);
        Assert.Equal(0, await Traces(person));
    }

    [Theory, MemberData(nameof(DeletionRaces))]
    public async Task LoyaltyWriteThatCommitsDuringAccountCleanup_IsForgotten(string area, string _)
    {
        var s = await Setup();
        var (person, write) = await DeletionRace(s, area);
        var key = await PersonLockKey(person);
        // The held café row stops the write after it took the person's lock.
        await using var holder = fixture.Context(false);
        await using var holding = await holder.Database.BeginTransactionAsync(Ct);
        await holder.Database.ExecuteSqlAsync($"""SELECT 1 FROM "LoyaltyBusinesses" WHERE "Id" = {s.Business.BusinessId} FOR UPDATE""", Ct);
        var writing = write();
        while (!await IsHeld(key)) { Assert.False(writing.IsCompleted); await Task.Delay(20, Ct); }

        await using var cleaner = fixture.Context(false);
        await using var cleaning = await cleaner.Database.BeginTransactionAsync(Ct);
        var cleanup = new LoyaltyPrivacyStore(cleaner, clock).ForgetPersonAsync(person, Ct);
        await LivePostgresServer.WaitForAdvisoryWaitersAsync(fixture.ConnectionString, key, 1, Ct);
        await holding.CommitAsync(Ct);
        await writing;
        Assert.NotEqual(0, await Traces(person));
        await cleanup;
        await cleaning.CommitAsync(Ct);

        Assert.Equal(0, await Traces(person));
    }

    private async Task<(Guid Person, Func<Task> Write)> DeletionRace(SetupData s, string area)
    {
        Guid guest = Person(), barista = Person();
        switch (area)
        {
            case "join": return (guest, () => InStore(x => x.JoinAsync(new(guest, s.Program.ProgramId, Guid.NewGuid()), Ct)));
            case "campaign": return (s.Seed.Owner, () => InStore(x =>
                x.CreateCampaignAsync(new(s.Seed.Owner, s.Business.BusinessId, s.Program.ProgramId, Guid.NewGuid(), Terms(s)), Ct)));
            case "invite": return (barista, () => Add(s, barista));
            case "accept":
                var waiting = await Add(s, barista);
                return (barista, () => Answer(barista, waiting.Id));
            case "visit":
                var visit = await Scanned(s, guest);
                return (guest, () => Confirm(visit));
            default:
                await Answer(barista, (await Add(s, barista)).Id);
                var token = (await Scan(s, guest, await Phone(s, barista))).VisitToken!;
                return (barista, () => Confirm(new(guest, Guid.NewGuid(), s.Seed.Shop.Id, s.Seed.Drink, token)));
        }

        async Task InStore<T>(Func<LoyaltyProgramStore, Task<T>> action)
        {
            await using var db = fixture.Context(false);
            await action(Store(db));
        }
    }

    private async Task<long> PersonLockKey(Guid person)
    {
        var name = "loyalty-person:" + person.ToString("N");
        await using var db = fixture.Context(false);
        return await db.Database.SqlQuery<long>($"""SELECT hashtextextended({name}, 0) AS "Value" """).SingleAsync(Ct);
    }

    private async Task<bool> IsHeld(long key)
    {
        await using var db = fixture.Context(false);
        return await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT 1 FROM pg_locks WHERE locktype = 'advisory' AND granted
                AND ((classid::bigint << 32) | objid::bigint) = {key}) AS "Value"
            """).SingleAsync(Ct);
    }

    private async Task<int> Traces(Guid person)
    {
        await using var db = fixture.Context(false);
        return await db.Set<LoyaltyMembership>().CountAsync(x => x.UserId == person, Ct)
            + await db.Set<LoyaltyVisit>().CountAsync(x => x.ShownByUserId == person, Ct)
            + await db.Set<LoyaltyStaffInvitation>().CountAsync(x => x.RecipientUserId == person || x.CreatorUserId == person, Ct)
            + await db.Set<LoyaltyStaffGrant>().CountAsync(x => x.UserId == person || x.RevokedByUserId == person, Ct)
            + await db.Set<LoyaltyOperationReceipt>().CountAsync(x => x.ActorId == person, Ct);
    }
}
