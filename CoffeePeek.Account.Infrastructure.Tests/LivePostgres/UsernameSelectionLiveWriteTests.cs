using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Testing;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class UsernameSelectionLiveWriteTests : IClassFixture<AccountLiveDatabase>
{
    private readonly AccountLiveDatabase database;
    public UsernameSelectionLiveWriteTests(AccountLiveDatabase database)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.database = database;
    }

    [Fact]
    public async Task TwoDevicesCannotOverwriteFirstChoiceOrItsAddress()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await AddAsync();
        await using var first = database.Context();
        await using var stale = database.Context();
        var left = await first.Users.SingleAsync(u => u.Id == id, ct);
        var right = await stale.Users.SingleAsync(u => u.Id == id, ct);
        var author = left.PublicAuthorId;
        left.SelectUsername(Username.Create("Chosen" + Guid.NewGuid().ToString("N")[..12]));
        right.SelectUsername(Username.Create("Other" + Guid.NewGuid().ToString("N")[..12]));
        await first.SaveChangesAsync(ct);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => stale.SaveChangesAsync(ct));
        await using var verify = database.Context();
        var actual = await verify.Users.SingleAsync(u => u.Id == id, ct);
        Assert.Equal(left.Username, actual.Username);
        Assert.Equal(left.PublicSlug, actual.PublicSlug);
        Assert.Equal(author, actual.PublicAuthorId);
        Assert.False(actual.UsernameSelectionRequired);
        Assert.Empty(actual.UsernameChangeHistoryUtc);
    }

    [Fact]
    public async Task UniqueConstraintFailureRollsBackNameAddressAndSetupFlag()
    {
        var ct = TestContext.Current.CancellationToken;
        var firstId = await AddAsync();
        var secondId = await AddAsync();
        await using var db = database.Context();
        var first = await db.Users.SingleAsync(u => u.Id == firstId, ct);
        var second = await db.Users.SingleAsync(u => u.Id == secondId, ct);
        var original = second.Username;
        var slug = second.PublicSlug;
        second.SelectUsername(first.Username);
        var conflict = await Assert.ThrowsAsync<ConflictException>(() => db.SaveChangesAsync(ct));
        Assert.Equal("USERNAME_TAKEN", conflict.ErrorCode);
        Assert.False(TransientDbConflict.Matches(conflict));
        await using var verify = database.Context();
        var actual = await verify.Users.SingleAsync(u => u.Id == secondId, ct);
        Assert.Equal(original, actual.Username);
        Assert.Equal(slug, actual.PublicSlug);
        Assert.True(actual.UsernameSelectionRequired);
        Assert.Empty(actual.UsernameChangeHistoryUtc);
    }

    private async Task<Guid> AddAsync()
    {
        await using var db = database.Context();
        var key = Guid.NewGuid().ToString("N");
        var user = User.CreateExternal("selection" + key + "@example.com", "GoogleProvider", key);
        db.Users.Add(user);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return user.Id;
    }
}
