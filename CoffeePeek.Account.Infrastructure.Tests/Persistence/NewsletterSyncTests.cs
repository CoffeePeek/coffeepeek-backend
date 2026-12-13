using System.Net;
using System.Net.Http.Json;
using CoffeePeek.Account.Application.Features.Newsletter;
using CoffeePeek.Account.Domain.Entities.RoleAggregate;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Infrastructure.Newsletter;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Account.Persistence.Newsletter;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace CoffeePeek.Account.Infrastructure.Tests.Persistence;

public sealed class NewsletterSyncTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static AccountDbContext Database() => new(new DbContextOptionsBuilder<AccountDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static readonly Guid Segment = Guid.NewGuid();
    private const string Address = "test+one@example.invalid";
    private static readonly Guid Contact = Guid.NewGuid();
    private static NewsletterSync Sync(AccountDbContext db, INewsletterContacts api) =>
        new(db, api, TimeProvider.System, NullLogger<NewsletterSync>.Instance);

    private static async Task<User> AcceptAsync(AccountDbContext db)
    {
        var user = User.CreateExternal(Address, "Google", "test1");
        user.SetNewsletterPreference(true, DateTime.UtcNow.AddDays(-1));
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);
        return user;
    }

    private sealed class FakeResend : HttpMessageHandler
    {
        public readonly List<string> Calls = [];
        public bool Muted;
        public bool Unavailable;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Assert.Equal("CoffeePeek-Newsletter/1.0", req.Headers.UserAgent.ToString());
            var call = req.Method + " " + req.RequestUri!.AbsolutePath;
            Calls.Add(call);
            if (call == "GET /contacts/" + Uri.EscapeDataString(Address)) return new(HttpStatusCode.NotFound);
            if (call == "POST /contacts")
            {
                Assert.Equal("{\"email\":\"test+one@example.invalid\"}",
                    (await req.Content!.ReadAsStringAsync(ct)).Replace("\\u002B", "+"));
                return new(HttpStatusCode.Created) { Content = JsonContent.Create(new { id = Contact }) };
            }
            if (call == "GET /contacts/" + Contact)
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { id = Contact, email = Address, unsubscribed = Muted }) };
            if (call == $"POST /contacts/{Contact}/segments/{Segment}")
                return new(Unavailable ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK);
            if (call == $"DELETE /contacts/{Contact}/segments/{Segment}") return new(HttpStatusCode.NotFound);
            throw new InvalidOperationException("Unexpected API call: " + call);
        }
    }

    [Fact]
    public void EmptyComposeDefaultsBindAndCannotEnableSync()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Newsletter:Enabled"] = "false",
            ["Newsletter:ApiKey"] = "",
            ["Newsletter:SegmentId"] = "",
            ["Newsletter:WebhookSecret"] = ""
        }).Build();
        var options = config.GetSection("Newsletter").Get<NewsletterOptions>()!;
        Assert.False(options.Enabled);
        Assert.Null(options.SegmentId);
        Assert.False(options.IsConfigured);
        options.Enabled = true;
        Assert.False(options.IsConfigured);
    }

    [Theory]
    [InlineData("blocked")]
    [InlineData("unsubscribed")]
    [InlineData("changed")]
    [InlineData("soft")]
    [InlineData("hard")]
    public async Task AddsOnlyAfterDurableContactThenReconcilesLossOfEligibility(string reason)
    {
        await using var db = Database();
        var user = await AcceptAsync(db);
        using var fake = new FakeResend();
        using var http = new HttpClient(fake) { BaseAddress = new Uri("https://mock.invalid/") };
        var sync = Sync(db, new ResendNewsletterContacts(http));
        Assert.True(await sync.ProcessOneAsync(Segment, Ct));
        Assert.Equal(Contact, (await db.NewsletterMemberships.SingleAsync(Ct)).ContactId);
        Assert.Equal(2, fake.Calls.Count);
        Assert.True(await sync.ProcessOneAsync(Segment, Ct));
        Assert.True((await db.NewsletterMemberships.SingleAsync(Ct)).Active);
        Assert.False(await sync.ProcessOneAsync(Segment, Ct));
        switch (reason)
        {
            case "blocked": user.SetBlocked(true); break;
            case "unsubscribed": user.SetNewsletterPreference(false, DateTime.UtcNow); break;
            case "changed": user.UpdateEmail("next@example.invalid"); break;
            case "soft": user.SetSoftDelete(); break;
            case "hard": db.Users.Remove(user); break;
        }
        await db.SaveChangesAsync(Ct);
        Assert.True(await sync.ProcessOneAsync(Segment, Ct));
        Assert.False(await sync.ProcessOneAsync(Segment, Ct));
        await CompleteFenceAsync(db, sync);
        Assert.Equal($"DELETE /contacts/{Contact}/segments/{Segment}", fake.Calls.Last());
        Assert.Equal(6, fake.Calls.Count);
    }

    [Fact]
    public async Task DisabledByDefaultAndUnconfirmedOrUndecidedAccountsAreNotExported()
    {
        Assert.False(new NewsletterOptions().Enabled);
        await using var db = Database();
        var user = User.Register(Address, "verify", "hash", Role.Create("User"));
        user.SetNewsletterPreference(true, DateTime.UtcNow);
        db.Users.AddRange(user, User.CreateExternal("default@example.invalid", "Google", "legacy"));
        await db.SaveChangesAsync(Ct);
        var contacts = new Mock<INewsletterContacts>(MockBehavior.Strict);
        var sync = Sync(db, contacts.Object);
        Assert.False(await sync.ProcessOneAsync(Segment, Ct));
        user.ConfirmEmail(user.Credentials.EmailConfirmationToken!);
        await db.SaveChangesAsync(Ct);
        contacts.Setup(x => x.FindAsync(Address, Ct)).ReturnsAsync(Contact);
        Assert.True(await sync.ProcessOneAsync(Segment, Ct));
        Assert.Equal(user.Id, (await db.NewsletterMemberships.SingleAsync(Ct)).AccountId);
    }

    [Fact]
    public async Task SuppressionNeverTriggersASubscribe()
    {
        await using var db = Database();
        var user = await AcceptAsync(db);
        using var fake = new FakeResend { Muted = true };
        using var http = new HttpClient(fake) { BaseAddress = new Uri("https://mock.invalid/") };
        var sync = Sync(db, new ResendNewsletterContacts(http));
        await sync.ProcessOneAsync(Segment, Ct);
        await sync.ProcessOneAsync(Segment, Ct);
        Assert.False(user.NewsletterOptIn);
        Assert.Equal(3, fake.Calls.Count);
        Assert.Equal($"GET /contacts/{Contact}", fake.Calls.Last());
        Assert.True(await sync.ProcessOneAsync(Segment, Ct));
        user.SetNewsletterPreference(true, DateTime.UtcNow);
        await db.SaveChangesAsync(Ct);
        Assert.False(await sync.ProcessOneAsync(Segment, Ct));
        await CompleteFenceAsync(db, sync);
        Assert.True(await sync.ProcessOneAsync(Segment, Ct));
        Assert.True(await sync.ProcessOneAsync(Segment, Ct));
        Assert.False(user.NewsletterOptIn);
        Assert.DoesNotContain(fake.Calls, c => c.StartsWith("POST ") && c.Contains("segments"));
    }

    [Fact]
    public async Task WithdrawalPreemptsIndeterminateRetry()
    {
        await using var db = Database();
        var user = await AcceptAsync(db);
        using var fake = new FakeResend { Unavailable = true };
        using var http = new HttpClient(fake) { BaseAddress = new Uri("https://mock.invalid/") };
        var sync = Sync(db, new ResendNewsletterContacts(http));
        await sync.ProcessOneAsync(Segment, Ct);
        await sync.ProcessOneAsync(Segment, Ct);
        Assert.Equal(1, (await db.NewsletterMemberships.SingleAsync(Ct)).Failures);
        Assert.False(await sync.ProcessOneAsync(Segment, Ct));
        user.SetNewsletterPreference(false, DateTime.UtcNow);
        await db.SaveChangesAsync(Ct);
        Assert.True(await sync.ProcessOneAsync(Segment, Ct));
        Assert.Equal($"DELETE /contacts/{Contact}/segments/{Segment}", fake.Calls.Last());
        Assert.False(await sync.ProcessOneAsync(Segment, Ct));
        await CompleteFenceAsync(db, sync);
        Assert.Equal(2, fake.Calls.Count(c => c.StartsWith("DELETE ")));
    }

    [Fact]
    public async Task RechecksAfterLookupBeforeCreatingProviderContact()
    {
        var settings = new DbContextOptionsBuilder<AccountDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AccountDbContext(settings);
        var user = await AcceptAsync(db);
        var api = new Mock<INewsletterContacts>(MockBehavior.Strict);
        api.Setup(x => x.FindAsync(Address, Ct)).Returns(async () =>
        {
            db.Users.Remove(user);
            await db.SaveChangesAsync(Ct);
            return (Guid?)null;
        });
        // Use an independent scope: the worker must see the committed deletion.
        await using var worker = new AccountDbContext(settings);
        Assert.True(await Sync(worker, api.Object).ProcessOneAsync(Segment, Ct));
        Assert.Empty(await db.NewsletterMemberships.ToListAsync(Ct));
        api.Verify(x => x.CreateAsync(It.IsAny<string>(), Ct), Times.Never);
    }

    [Fact]
    public async Task SuccessfulAddRacingWithOptOutIsCompensatedTwice()
    {
        await using var db = Database();
        var user = await AcceptAsync(db);
        var api = new Mock<INewsletterContacts>(MockBehavior.Strict);
        api.Setup(x => x.FindAsync(Address, Ct)).ReturnsAsync(Contact);
        api.Setup(x => x.IsDeliverableAsync(Contact, Address, Ct)).ReturnsAsync(true);
        api.Setup(x => x.SetMembershipAsync(Contact, Segment, true, Ct)).Returns(async () =>
        {
            user.SetNewsletterPreference(false, DateTime.UtcNow);
            await db.SaveChangesAsync(Ct);
        });
        api.Setup(x => x.SetMembershipAsync(Contact, Segment, false, Ct)).Returns(Task.CompletedTask);
        var sync = Sync(db, api.Object);
        Assert.True(await sync.ProcessOneAsync(Segment, Ct));
        Assert.True(await sync.ProcessOneAsync(Segment, Ct));
        api.Verify(x => x.SetMembershipAsync(Contact, Segment, false, Ct), Times.Once);
        await CompleteFenceAsync(db, sync);
        api.Verify(x => x.SetMembershipAsync(Contact, Segment, false, Ct), Times.Exactly(2));
    }

    private static async Task CompleteFenceAsync(AccountDbContext db, NewsletterSync sync)
    {
        var row = await db.NewsletterMemberships.SingleAsync(Ct);
        Assert.True(row.Removing);
        Assert.True(row.NextAttemptUtc > DateTime.UtcNow.AddMinutes(14));
        row.NextAttemptUtc = DateTime.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync(Ct);
        Assert.True(await sync.ProcessOneAsync(Segment, Ct));
        Assert.Empty(await db.NewsletterMemberships.ToListAsync(Ct));
    }
}
