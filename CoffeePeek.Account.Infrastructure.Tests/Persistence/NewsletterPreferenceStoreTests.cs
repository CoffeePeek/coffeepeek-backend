using CoffeePeek.Account.Domain.Entities.RoleAggregate;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Account.Persistence.Newsletter;
using CoffeePeek.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Infrastructure.Tests.Persistence;

public sealed class NewsletterPreferenceStoreTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static DbContextOptions<AccountDbContext> NewOptions() =>
        new DbContextOptionsBuilder<AccountDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
    private static NewsletterPreferenceStore Store(AccountDbContext db) => new(db, TimeProvider.System);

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

        Assert.Equal("pending_confirmation", (await Store(db).SetAsync(user.Id, true, Ct)).Status);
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
        Assert.Equal("subscribed", (await Store(db).SetAsync(accepted.Id, true, Ct)).Status);
        Assert.Equal("unsubscribed", (await Store(db).SetAsync(refused.Id, false, Ct)).Status);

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
            await Assert.ThrowsAsync<NotFoundException>(() => Store(db).SetAsync(id, true, Ct));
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
        user.UpdateEmail("changed@example.com");
        await current.SaveChangesAsync(Ct);

        await Assert.ThrowsAsync<ConflictException>(() => Store(stale).SetAsync(user.Id, true, Ct));
        Assert.Equal("pending_confirmation", (await Store(current).GetAsync(user.Id, Ct)).Status);
    }
}
