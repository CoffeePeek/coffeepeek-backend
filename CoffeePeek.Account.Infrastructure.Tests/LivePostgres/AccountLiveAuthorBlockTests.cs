using System.Security.Cryptography;
using System.Text;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Infrastructure.Tests.Persistence;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Account.Persistence.Profiles;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Testing;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CoffeePeek.Account.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class AccountLiveAuthorBlockTests : IClassFixture<AccountLiveDatabase>
{
    private readonly AccountLiveDatabase fixture;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    public AccountLiveAuthorBlockTests(AccountLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }

    [Fact]
    public async Task MigratedDatabaseSerializesConcurrentBlockAndFollow_AndKeepsUnblockDirectional()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var a = await fixture.RegisterAsync("Blocker" + suffix, true, Ct);
        var b = await fixture.RegisterAsync("Author" + suffix, true, Ct);
        await using var read = fixture.Context();
        var publicA = await read.Users.Where(x => x.Id == a).Select(x => x.PublicAuthorId).SingleAsync(Ct);
        var publicB = await read.Users.Where(x => x.Id == b).Select(x => x.PublicAuthorId).SingleAsync(Ct);
        publicA.Should().NotBe(a).And.NotBe(Guid.Empty); publicB.Should().NotBe(b).And.NotBe(publicA);
        async Task Block(bool reverse)
        {
            await using var db = fixture.Context();
            await UserBlockStoreTests.Store(db).SetAsync(reverse ? b : a, reverse ? publicA : publicB, true, Ct);
        }
        async Task Follow(bool reverse)
        {
            await using var db = fixture.Context();
            try { await ProfileSocialStoreTests.Store(db).SetAsync(reverse ? b : a, reverse ? a : b, true, Ct); }
            catch (NotFoundException) { /* A committed block wins over the racing follow. */ }
        }
        await Task.WhenAll(Enumerable.Range(0, 12).Select(i => i % 3 == 0 ? Block(false) : Follow(i % 2 == 0)));
        (await read.UserBlocks.CountAsync(x => x.BlockerId == a && x.BlockedId == b, Ct)).Should().Be(1);
        (await read.UserFollows.CountAsync(x => (x.FollowerId == a && x.FollowedId == b) || (x.FollowerId == b && x.FollowedId == a), Ct)).Should().Be(0);
        (await UserBlockStoreTests.Store(read).FindOutgoingAsync(a, b, Ct))!.AuthorId.Should().Be(publicB);
        (await UserBlockStoreTests.Store(read).FindOutgoingAsync(b, a, Ct)).Should().BeNull();
        await Block(true);
        await UserBlockStoreTests.Store(read).SetAsync(a, publicB, false, Ct);
        (await UserBlockStoreTests.Store(read).ExcludedUserIdsAsync(a, Ct)).Should().Contain(b);
        await UserBlockStoreTests.Store(read).SetAsync(b, publicA, false, Ct);
        (await UserBlockStoreTests.Store(read).ExcludedUserIdsAsync(a, Ct)).Should().NotContain(b);
    }

    [Fact]
    public async Task ListPaginatesInSqlAndAcceptsExistingCursorsUntilTheListChanges()
    {
        var viewerId = await fixture.RegisterAsync("PagedBlocker", true, Ct);
        await using var seed = fixture.Context(false);
        var role = await seed.Roles.SingleAsync(r => r.Name == "User", Ct);
        var targets = Enumerable.Range(1, 12).Select(index =>
            User.Register($"blocked-{index}@example.com", $"BlockedAuthor{index}", "hash", role)).ToArray();
        seed.Users.AddRange(targets);
        seed.UserBlocks.AddRange(targets.Select(u => new UserBlock(viewerId, u.Id)));
        await seed.SaveChangesAsync(Ct);
        var tiedTime = new DateTime(2026, 1, 15, 9, 30, 0, DateTimeKind.Utc).AddTicks(1234560);
        await seed.UserBlocks.Where(b => b.BlockerId == viewerId)
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.CreatedAtUtc, tiedTime), Ct);
        var newest = targets[^1];
        await seed.UserBlocks.Where(b => b.BlockerId == viewerId && b.BlockedId == newest.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.CreatedAtUtc, tiedTime.AddHours(1)), Ct);
        targets[0].SetSoftDelete();
        await seed.SaveChangesAsync(Ct);

        var legacyRows = await seed.UserBlocks.Where(b => b.BlockerId == viewerId)
            .Join(seed.Users, b => b.BlockedId, u => u.Id, (b, u) => new { u.PublicAuthorId, b.CreatedAtUtc })
            .OrderByDescending(x => x.CreatedAtUtc).ThenBy(x => x.PublicAuthorId).ToArrayAsync(Ct);
        var legacyContent = string.Join(";", legacyRows.Select(x => $"{x.PublicAuthorId:N}:{x.CreatedAtUtc.Ticks}"));
        var legacyRevision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(legacyContent)));
        var legacyCursor = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{legacyRevision}:4"));

        var commands = new List<string>();
        var options = new DbContextOptionsBuilder<AccountDbContext>().UseNpgsql(fixture.ConnectionString)
            .LogTo(commands.Add, [RelationalEventId.CommandExecuted]).Options;
        await using var read = new AccountDbContext(options);
        var store = UserBlockStoreTests.Store(read);
        var first = await store.ListAsync(viewerId, 4, null, Ct);
        var second = await store.ListAsync(viewerId, 5, legacyCursor, Ct);
        var last = await store.ListAsync(viewerId, 5, second.NextCursor, Ct);
        Assert.Equal(legacyRevision, first.Revision);
        Assert.Equal(legacyCursor, first.NextCursor);
        Assert.Equal(legacyRevision, last.Revision);
        Assert.Null(last.NextCursor);
        var paged = first.Items.Concat(second.Items).Concat(last.Items).ToArray();
        Assert.Equal(legacyRows.Select(x => x.PublicAuthorId), paged.Select(x => x.AuthorId));
        var deleted = Assert.Single(paged, item => item.AuthorId == targets[0].PublicAuthorId);
        Assert.Equal("Недоступный автор", deleted.UserName);
        Assert.Null(deleted.Address);
        Assert.Null(deleted.AvatarUrl);
        Assert.Equal(6, commands.Count);
        Assert.Equal(3, commands.Count(sql => sql.Contains("LIMIT", StringComparison.Ordinal) && sql.Contains("\"Username\"", StringComparison.Ordinal)));

        var unblocked = await store.SetAsync(viewerId, newest.PublicAuthorId, false, Ct);
        Assert.False(unblocked.IsBlocked);
        Assert.NotEqual(legacyRevision, unblocked.Revision);
        Assert.Equal(unblocked.Revision, (await store.ListAsync(viewerId, 4, null, Ct)).Revision);
        await Assert.ThrowsAsync<ValidationException>(() => store.ListAsync(viewerId, 4, legacyCursor, Ct));
    }
}
