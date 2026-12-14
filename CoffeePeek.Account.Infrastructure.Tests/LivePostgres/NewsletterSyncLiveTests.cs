using CoffeePeek.Account.Application.Features.Newsletter;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Newsletter;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace CoffeePeek.Account.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class NewsletterSyncLiveTests(AccountLiveDatabase fixture) : IClassFixture<AccountLiveDatabase>
{
    [Fact]
    public async Task RecordedOptOutSurvivesReplayAndTriggersSegmentRemoval()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        var ct = TestContext.Current.CancellationToken;
        await using var a = fixture.Context();
        await using var b = fixture.Context();
        var id = Guid.NewGuid().ToString("N");
        var address = id + "@example.invalid";
        var user = User.CreateExternal(address, "Google", id);
        user.SetNewsletterPreference(true, DateTime.UtcNow.AddDays(-1));
        a.Users.Add(user);
        await a.SaveChangesAsync(ct);
        var segment = Guid.NewGuid();
        var contact = Guid.NewGuid();
        var api = new Mock<INewsletterContacts>(MockBehavior.Strict);
        api.Setup(x => x.FindAsync(address, ct)).ReturnsAsync(contact);
        api.Setup(x => x.IsDeliverableAsync(contact, address, ct)).ReturnsAsync(true);
        api.Setup(x => x.SetMembershipAsync(contact, segment, true, ct)).Returns(Task.CompletedTask);
        api.Setup(x => x.SetMembershipAsync(contact, segment, false, ct)).Returns(Task.CompletedTask);
        var sync = new NewsletterSync(b, api.Object, TimeProvider.System, NullLogger<NewsletterSync>.Instance);
        Assert.True(await sync.ProcessOneAsync(segment, ct));
        Assert.False((await a.NewsletterMemberships.AsNoTracking().SingleAsync(ct)).Active);
        Assert.True(await sync.ProcessOneAsync(segment, ct));
        Assert.True((await a.NewsletterMemberships.AsNoTracking().SingleAsync(ct)).Active);
        var occurredAt = DateTimeOffset.UtcNow;
        await sync.SuppressAsync(contact, address, occurredAt.AddDays(-2), ct);
        await sync.SuppressAsync(contact, "wrong@example.invalid", occurredAt, ct);
        Assert.True(await a.Users.AsNoTracking().Where(u => u.Id == user.Id).Select(u => u.NewsletterOptIn).SingleAsync(ct));
        await sync.SuppressAsync(contact, address, occurredAt, ct);
        var updated = await a.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id, ct);
        Assert.False(updated.NewsletterOptIn);
        await sync.SuppressAsync(contact, address, occurredAt, ct);
        Assert.Equal(updated.NewsletterPreferenceRevision, await a.Users.AsNoTracking()
            .Where(u => u.Id == user.Id).Select(u => u.NewsletterPreferenceRevision).SingleAsync(ct));
        Assert.True(await sync.ProcessOneAsync(segment, ct));
        Assert.False(await sync.ProcessOneAsync(segment, ct));
        api.Verify(x => x.SetMembershipAsync(contact, segment, true, ct), Times.Once);
        api.Verify(x => x.SetMembershipAsync(contact, segment, false, ct), Times.Once);
    }
}
