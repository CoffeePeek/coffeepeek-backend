using CoffeePeek.Account.Application.Features.Newsletter;
using CoffeePeek.Account.Domain.Entities.RoleAggregate;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Account.Persistence.Newsletter;
using CoffeePeek.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CoffeePeek.Account.Infrastructure.Tests.Persistence;

public sealed class NewsletterPreferenceStoreTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static DbContextOptions<AccountDbContext> NewOptions() =>
        new DbContextOptionsBuilder<AccountDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
    private static NewsletterPreferenceStore Store(AccountDbContext db) => new(db, TimeProvider.System);

    private static async Task<NewsletterPreference> SetCurrent(AccountDbContext db, Guid id, bool enabled)
    {
        var store = Store(db);
        var current = await store.GetAsync(id, Ct);
        return await store.SetAsync(id, enabled, current.Revision, Ct);
    }

    [Fact]
    public async Task DefaultIsEnabledButDoesNotRecordOrActivateConsent()
    {
        await using var db = new AccountDbContext(NewOptions());
        var user = User.CreateExternal("default@example.com", "Google", "newsletter-default");
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);

        var result = await Store(db).GetAsync(user.Id, Ct);
        Assert.True(result.Enabled);
        Assert.Equal("pending_confirmation", result.Status);
        Assert.Null(user.NewsletterOptIn);
        Assert.Null(user.NewsletterPreferenceUpdatedAtUtc);
        Assert.Null(user.NewsletterPreferenceRevision);
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task UnconfirmedAddressNeedsConfirmationEvenAfterExplicitOptIn()
    {
        await using var db = new AccountDbContext(NewOptions());
        var user = User.Register("verify@example.com", "verify", "hash", Role.Create("User"));
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);

        Assert.Equal("pending_email_verification", (await SetCurrent(db, user.Id, true)).Status);
        Assert.True(user.NewsletterOptIn);
        Assert.NotNull(user.NewsletterPreferenceUpdatedAtUtc);

        user.ConfirmEmail(user.Credentials.EmailConfirmationToken!);
        await db.SaveChangesAsync(Ct);
        Assert.Equal("subscribed", (await Store(db).GetAsync(user.Id, Ct)).Status);
    }

    [Fact]
    public async Task AddressChangeNeverTransfersOptInButPreservesOptOut()
    {
        var options = NewOptions();
        await using var db = new AccountDbContext(options);
        var accepted = User.CreateExternal("old@example.com", "Google", "newsletter-accepted");
        var refused = User.CreateExternal("refuse@example.com", "Google", "newsletter-refused");
        db.Users.AddRange(accepted, refused);
        await db.SaveChangesAsync(Ct);
        Assert.Equal("subscribed", (await SetCurrent(db, accepted.Id, true)).Status);
        Assert.Equal("unsubscribed", (await SetCurrent(db, refused.Id, false)).Status);

        accepted.UpdateEmail("new@example.com");
        accepted.ConfirmEmail(accepted.Credentials.EmailConfirmationToken!);
        refused.UpdateEmail("still-refuse@example.com");
        refused.ConfirmEmail(refused.Credentials.EmailConfirmationToken!);
        await db.SaveChangesAsync(Ct);

        await using var reopened = new AccountDbContext(options);
        Assert.Equal("pending_confirmation", (await Store(reopened).GetAsync(accepted.Id, Ct)).Status);
        var optOut = await Store(reopened).GetAsync(refused.Id, Ct);
        Assert.False(optOut.Enabled);
        Assert.Equal("unsubscribed", optOut.Status);
    }

    [Fact]
    public async Task DeletedBlockedAndMissingAccountsCannotUseTheRouteStore()
    {
        await using var db = new AccountDbContext(NewOptions());
        var blocked = User.CreateExternal("blocked@example.com", "Google", "newsletter-blocked");
        blocked.SetBlocked(true);
        var deleted = User.CreateExternal("deleted@example.com", "Google", "newsletter-deleted");
        deleted.SetSoftDelete();
        db.Users.AddRange(blocked, deleted);
        await db.SaveChangesAsync(Ct);

        foreach (var id in new[] { blocked.Id, deleted.Id, Guid.NewGuid() })
        {
            await Assert.ThrowsAsync<NotFoundException>(() => Store(db).GetAsync(id, Ct));
            await Assert.ThrowsAsync<NotFoundException>(() => Store(db).SetAsync(id, true, new string('0', 64), Ct));
        }
    }

    [Fact]
    public async Task AStaleFirstOptInCannotCovertlyMoveToANewAddress()
    {
        var options = NewOptions();
        await using var current = new AccountDbContext(options);
        var user = User.CreateExternal("race@example.com", "Google", "newsletter-race");
        current.Users.Add(user);
        await current.SaveChangesAsync(Ct);

        await using var stale = new AccountDbContext(options);
        await stale.Users.SingleAsync(Ct);
        var snapshot = await Store(stale).GetAsync(user.Id, Ct);
        user.UpdateEmail("changed@example.com");
        await current.SaveChangesAsync(Ct);

        await Assert.ThrowsAsync<ConflictException>(() => Store(stale).SetAsync(user.Id, true, snapshot.Revision, Ct));
        Assert.Equal("pending_confirmation", (await Store(current).GetAsync(user.Id, Ct)).Status);
    }

    [Fact]
    public async Task SameNormalizedAddressKeepsVerificationAndConsent()
    {
        await using var db = new AccountDbContext(NewOptions());
        var user = User.CreateExternal("current@example.invalid", "Google", "newsletter-same");
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);
        var before = await SetCurrent(db, user.Id, true);

        Assert.False(user.UpdateEmail(" CURRENT@example.invalid  "));
        Assert.True(user.Credentials.EmailConfirmed);
        Assert.Null(user.Credentials.EmailConfirmationToken);
        Assert.Equal(before, await Store(db).GetAsync(user.Id, Ct));
    }

    [Fact]
    public async Task OldScreenFailsAfterAddressChangeEvenInANewRequest()
    {
        var options = NewOptions();
        await using var db = new AccountDbContext(options);
        var user = User.CreateExternal("stable@example.invalid", "Google", "newsletter-stale-screen");
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);
        var original = await Store(db).GetAsync(user.Id, Ct);
        user.UpdateEmail("changed@example.invalid");
        user.ConfirmEmail(user.Credentials.EmailConfirmationToken!);
        await db.SaveChangesAsync(Ct);

        await using var next = new AccountDbContext(options);
        await Assert.ThrowsAsync<ConflictException>(() => Store(next).SetAsync(user.Id, true, original.Revision, Ct));
        Assert.Equal("pending_confirmation", (await Store(next).GetAsync(user.Id, Ct)).Status);
    }

    [Fact]
    public async Task OptOutInvalidatesAnOldScreenAndCannotBeTransferredBetweenAccounts()
    {
        var options = NewOptions();
        await using var db = new AccountDbContext(options);
        var first = User.CreateExternal("one@example.invalid", "Google", "newsletter-one");
        var second = User.CreateExternal("two@example.invalid", "Google", "newsletter-two");
        db.Users.AddRange(first, second);
        await db.SaveChangesAsync(Ct);
        var old = await Store(db).GetAsync(first.Id, Ct);
        Assert.NotEqual(old.Revision, (await Store(db).GetAsync(second.Id, Ct)).Revision);
        await Assert.ThrowsAsync<ConflictException>(() => Store(db).SetAsync(second.Id, true, old.Revision, Ct));
        await Store(db).SetAsync(first.Id, false, old.Revision, Ct);
        await using var next = new AccountDbContext(options);
        await Assert.ThrowsAsync<ConflictException>(() => Store(next).SetAsync(first.Id, true, old.Revision, Ct));
        Assert.Equal("unsubscribed", (await Store(next).GetAsync(first.Id, Ct)).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AccountDisableRacingPreferenceWriteIsRejected(bool blocked)
    {
        var options = NewOptions();
        await using var current = new AccountDbContext(options);
        var user = User.CreateExternal("disable@example.invalid", "Google", "newsletter-disable");
        current.Users.Add(user);
        await current.SaveChangesAsync(Ct);
        var beforeWrite = new BeforeWrite(async () =>
        {
            if (blocked) user.SetBlocked(true);
            else user.SetSoftDelete();
            await current.SaveChangesAsync(Ct);
        });
        var racingOptions = new DbContextOptionsBuilder<AccountDbContext>(options)
            .AddInterceptors(beforeWrite).Options;
        await using var stale = new AccountDbContext(racingOptions);
        var snapshot = await Store(stale).GetAsync(user.Id, Ct);
        await Assert.ThrowsAsync<ConflictException>(() => Store(stale).SetAsync(user.Id, true, snapshot.Revision, Ct));
        Assert.Null(user.NewsletterOptIn);
    }

    private sealed class BeforeWrite(Func<Task> callback) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await callback();
            return result;
        }
    }
}
