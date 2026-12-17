using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Newsletter;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class NewsletterPreferenceLiveTests(AccountLiveDatabase fixture) : IClassFixture<AccountLiveDatabase>
{
    [Fact]
    public async Task CurrentAccountDecisionAndAddressCannotBeOverriddenByOldScreens()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        var ct = TestContext.Current.CancellationToken;
        await using var a = fixture.Context();
        await using var b = fixture.Context();
        var id = Guid.NewGuid().ToString("N");
        var user = User.CreateExternal(id + "@example.invalid", "Google", id);
        a.Users.Add(user);
        await a.SaveChangesAsync(ct);
        var first = new NewsletterPreferenceStore(a, TimeProvider.System);
        var second = new NewsletterPreferenceStore(b, TimeProvider.System);

        var initial = await second.GetAsync(user.Id, ct);
        Assert.True(initial.Enabled);
        Assert.Equal("pending_confirmation", initial.Status);
        Assert.Null(await b.Users.Where(u => u.Id == user.Id).Select(u => u.NewsletterOptIn).SingleAsync(ct));

        var accepted = await first.SetAsync(user.Id, true, initial.Revision, ct);
        Assert.Equal("subscribed", (await second.GetAsync(user.Id, ct)).Status);
        var declined = await second.SetAsync(user.Id, false, accepted.Revision, ct);
        Assert.Equal("unsubscribed", declined.Status);
        a.ChangeTracker.Clear();
        await Assert.ThrowsAsync<ConflictException>(() => first.SetAsync(user.Id, true, accepted.Revision, ct));

        b.ChangeTracker.Clear();
        var renamed = await b.Users.SingleAsync(u => u.Id == user.Id, ct);
        renamed.UpdateEmail("new-" + id + "@example.invalid");
        await b.SaveChangesAsync(ct);
        a.ChangeTracker.Clear();
        await Assert.ThrowsAsync<ConflictException>(() => first.SetAsync(user.Id, true, declined.Revision, ct));
        Assert.Equal("unsubscribed", (await first.GetAsync(user.Id, ct)).Status);
    }
}
