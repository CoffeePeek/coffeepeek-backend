using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using CoffeePeek.Contract.Dtos.Attribution;
using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;
using CoffeePeek.Shops.Infrastructure.Attribution;
using CoffeePeek.Shops.Infrastructure.Tests.Attribution;
using CoffeePeek.Shops.Persistance.Attribution;
using CoffeePeek.Testing;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;
namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed partial class AttributionDeliveryLiveTests : IAsyncLifetime
{
    private readonly ShopsLiveDatabase database = new();
    private readonly AttributionTestClock clock = new();
    private readonly AttributionTestAccounts accounts = new();
    private readonly AttributionTestTransport transport = new();
    private readonly AttributionOptions collection = new() { AnalyticsEnabled = true };
    private readonly AttributionDeliveryOptions delivery = new() { Enabled = true, Host = "https://eu.i.posthog.com", ProjectToken = "phc_local_test_only", RequestTimeoutSeconds = 2 };
    private readonly AttributionSecrets secrets = new(new EphemeralDataProtectionProvider());
    private CancellationToken Ct => TestContext.Current.CancellationToken;
    public AttributionDeliveryLiveTests()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
    }
    public ValueTask InitializeAsync() => database.InitializeAsync();
    public async ValueTask DisposeAsync()
    {
        transport.Dispose();
        await database.DisposeAsync();
    }
    private AttributionStore Core(CoffeePeek.Shops.Persistance.Configuration.ShopsDbContext db) => new(db, accounts, new AttributionTestDestinations(), secrets, Options.Create(collection), clock);
    private async Task Run(IAttributionAccountLookup? lookup = null)
    {
        await using var db = database.Context();
        var sender = new AttributionCaptureClient(transport, Options.Create(delivery), clock);
        await new AttributionOutboxDispatcher(new AttributionOutboxStore(db, clock), lookup ?? accounts, sender, Options.Create(delivery), Options.Create(collection), clock).RunOnceAsync(Ct);
    }
    private async Task<(Guid Observer, string Token, Guid[] Events)> Seed(int count = 2, Guid? actor = null, Guid? shareOwner = null)
    {
        await using var db = database.Context();
        var token = AttributionSecrets.Token();
        var context = new AttributionClientContext("web", "1.0.0", "development", "browser_opt_in", "acquisition-v1", actor?.ToString() ?? Guid.NewGuid().ToString());
        var revision = actor.HasValue ? accounts.Items[actor.Value].PreferenceRevision : "acquisition-v1";
        var observer = new AttributionObserver
        {
            TokenHash = AttributionSecrets.Hash(token),
            UserId = actor,
            SdkDistinctId = context.SdkDistinctId,
            ContextJson = JsonSerializer.Serialize(context, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            PermissionBasis = context.PermissionBasis,
            PermissionRevision = revision,
            CreatedAtUtc = clock.Now,
            AllowedUntilUtc = clock.Now.AddHours(24)
        };
        db.Add(observer);
        Guid? share = null;
        Guid? link = null;
        if (shareOwner.HasValue)
        {
            var outgoing = new AcquisitionLink
            {
                Code = AttributionSecrets.Token(),
                Title = "Shared",
                Kind = "user_share",
                Source = "coffeepeek_user",
                CreatedAtUtc = clock.Now,
                DestinationJson = "{\"kind\":\"home\"}",
                SourceJson = "{\"source\":\"coffeepeek_user\",\"medium\":\"referral\"}",
                CanonicalPath = "/"
            };
            var row = new AcquisitionShare { LinkId = outgoing.Id, OwnerUserId = shareOwner, CreatedAtUtc = clock.Now };
            db.Add(outgoing);
            db.Add(row);
            share = row.Id;
            link = outgoing.Id;
        }
        var ids = new List<Guid>();
        for (var i = 0; i < count; i++)
        {
            var id = Guid.CreateVersion7();
            ids.Add(id);
            var properties = new Dictionary<string, object?>
            {
                ["event_id"] = id.ToString(),
                ["event_schema_version"] = 2,
                ["attribution_schema_version"] = 1,
                ["attribution_model_version"] = 1,
                ["event_origin"] = "server",
                ["app"] = "coffee-peek-backend",
                ["platform"] = "server",
                ["app_version"] = "1.0.0",
                ["environment"] = "development",
                ["auth_state"] = actor.HasValue ? "signed_in" : "guest",
                ["page_type"] = "server",
                ["attribution_status"] = "known",
                ["acquisition_source"] = "instagram",
                ["acquisition_medium"] = "organic_social",
                ["attribution_method"] = "tracked_link",
                ["client_platform"] = "web",
                ["client_app"] = "coffee-peek",
                ["client_app_version"] = "1.0.0",
                ["touch_id"] = Guid.NewGuid().ToString()
            };
            if (share.HasValue)
            {
                properties["share_id"] = share.ToString();
                properties["link_id"] = link.ToString();
            }
            var payload = new
            {
                @event = "acquisition_touch_observed",
                uuid = id.ToString(),
                distinct_id = context.SdkDistinctId,
                timestamp = clock.Now.ToString("O"),
                options = new
                {
                    process_person_profile = actor.HasValue
                },
                properties
            };
            db.Add(new AttributionOutboxEvent
            {
                Id = id,
                DeduplicationKey = "test:" + id,
                ObserverId = observer.Id,
                UserId = actor,
                Event = "acquisition_touch_observed",
                PayloadJson = JsonSerializer.Serialize(payload),
                CreatedAtUtc = clock.Now,
                OccurredAtUtc = clock.Now,
                PermissionBasis = context.PermissionBasis,
                PermissionRevision = revision
            });
        }
        await db.SaveChangesAsync(Ct);
        return (observer.Id, token, ids.ToArray());
    }
    [Fact]
    public async Task PartialAckRetriesOnlyUnresolvedWithStableIdentityAndNewHeaders()
    {
        var seeded = await Seed();
        transport.Reply = request => Task.FromResult(AttributionTestTransport.Ack(request, "ok", "retry"));
        await Run();
        await using (var read = database.Context())
        {
            var rows = await read.Set<AttributionOutboxEvent>().OrderBy(x => x.Id).ToArrayAsync(Ct);
            Assert.Single(rows.Where(x => x.State == "accepted"));
            Assert.Single(rows.Where(x => x.State == "pending"));
            Assert.Equal("{}", rows.Single(x => x.State == "accepted").PayloadJson);
        }
        clock.Advance(TimeSpan.FromMinutes(1));
        transport.Reply = null;
        await Run();
        Assert.Equal(2, transport.Requests.Count);
        var first = transport.Requests[0];
        var retry = transport.Requests[1];
        Assert.Equal(first.RequestId, retry.RequestId);
        Assert.Equal(1, first.Attempt);
        Assert.Equal(2, retry.Attempt);
        Assert.NotEqual(first.Timestamp, retry.Timestamp);
        using var original = JsonDocument.Parse(first.Body);
        using var repeated = JsonDocument.Parse(retry.Body);
        Assert.Equal(2, original.RootElement.GetProperty("batch").GetArrayLength());
        var resent = Assert.Single(repeated.RootElement.GetProperty("batch").EnumerateArray());
        Assert.Contains(original.RootElement.GetProperty("batch").EnumerateArray(), x => x.GetProperty("uuid").GetString() == resent.GetProperty("uuid").GetString() && x.GetProperty("timestamp").GetString() == resent.GetProperty("timestamp").GetString());
        Assert.True(resent.GetProperty("options").GetProperty("disable_skew_correction").GetBoolean());
        Assert.Equal("Bearer", first.Scheme);
        Assert.Equal("/i/v1/analytics/events", first.Endpoint.AbsolutePath);
        Assert.Equal("coffeepeek-outbox/1.0.0", first.SdkInfo);
    }
    [Theory]
    [InlineData("warning", "accepted")]
    [InlineData("drop", "dropped")]
    public async Task FinalPerEventResultsNeverRetry(string status, string state)
    {
        await Seed();
        transport.Reply = request => Task.FromResult(AttributionTestTransport.Ack(request, status));
        await Run();
        clock.Advance(TimeSpan.FromMinutes(1));
        await Run();
        Assert.Single(transport.Requests);
        await using var db = database.Context();
        Assert.All(await db.Set<AttributionOutboxEvent>().ToArrayAsync(Ct), x => { Assert.Equal(state, x.State); Assert.Equal("{}", x.PayloadJson); });
    }
    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(402)]
    [InlineData(413)]
    [InlineData(415)]
    [InlineData(302)]
    [InlineData(501)]
    public async Task NonRetryableHttpStatusesAreTerminal(int status)
    {
        await Seed();
        transport.Reply = _ => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status));
        await Run();
        clock.Advance(TimeSpan.FromMinutes(1));
        await Run();
        Assert.Single(transport.Requests);
        await using var db = database.Context();
        Assert.All(await db.Set<AttributionOutboxEvent>().ToArrayAsync(Ct), x => { Assert.Equal("dropped", x.State); Assert.Equal(status, x.LastHttpStatus); });
    }
    [Theory]
    [InlineData(404)]
    [InlineData(408)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(504)]
    public async Task RetryableStatusHonorsRetryAfterAndDoesNotSendEarly(int status)
    {
        await Seed();
        transport.Reply = _ => { var response = new HttpResponseMessage((HttpStatusCode)status); response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(2)); return Task.FromResult(response); };
        await Run();
        clock.Advance(TimeSpan.FromMinutes(1));
        await Run();
        Assert.Single(transport.Requests);
        clock.Advance(TimeSpan.FromMinutes(1));
        transport.Reply = null;
        await Run();
        Assert.Equal(2, transport.Requests.Count);
        Assert.Equal(transport.Requests[0].RequestId, transport.Requests[1].RequestId);
    }
    [Fact]
    public async Task NetworkFailureIsRetriedWithoutChangingEventUuid()
    {
        await Seed(1);
        transport.Reply = _ => throw new HttpRequestException("do not log raw transport details");
        await Run();
        clock.Advance(TimeSpan.FromMinutes(1));
        transport.Reply = null;
        await Run();
        Assert.Equal(2, transport.Requests.Count);
        using var a = JsonDocument.Parse(transport.Requests[0].Body);
        using var b = JsonDocument.Parse(transport.Requests[1].Body);
        Assert.Equal(a.RootElement.GetProperty("batch")[0].GetProperty("uuid").GetGuid(), b.RootElement.GetProperty("batch")[0].GetProperty("uuid").GetGuid());
    }
    [Fact]
    public async Task MalformedSuccessIsNeverTreatedAsAcceptedOrRetried()
    {
        await Seed();
        transport.Reply = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"status\":\"Ok\"}") });
        await Run();
        clock.Advance(TimeSpan.FromMinutes(1));
        await Run();
        Assert.Single(transport.Requests);
        await using var db = database.Context();
        Assert.All(await db.Set<AttributionOutboxEvent>().ToArrayAsync(Ct), x => { Assert.Equal("dropped", x.State); Assert.Equal("invalid_ack", x.LastOutcomeCode); });
    }
    [Fact]
    public async Task MissingConfigurationIsNoOpWithoutLeasingOrLosingWork()
    {
        await Seed();
        delivery.ProjectToken = "";
        await Run();
        Assert.Empty(transport.Requests);
        await using var db = database.Context();
        Assert.All(await db.Set<AttributionOutboxEvent>().ToArrayAsync(Ct), x => { Assert.Equal(0, x.Attempts); Assert.Null(x.LeaseToken); Assert.Equal("pending", x.State); });
    }
    [Fact]
    public async Task AccountDenialCancelsAllObserversAndReenableDoesNotReviveWork()
    {
        var actor = accounts.Add();
        await Seed(actor: actor);
        await Seed(actor: actor);
        accounts.Items[actor] = accounts.Items[actor] with
        {
            AnalyticsEnabled = false,
            PreferenceRevision = "disabled"
        };
        await Run();
        Assert.Empty(transport.Requests);
        accounts.Items[actor] = accounts.Items[actor] with
        {
            AnalyticsEnabled = true,
            PreferenceRevision = "reenabled"
        };
        clock.Advance(TimeSpan.FromMinutes(1));
        await Run();
        Assert.Empty(transport.Requests);
        await using var db = database.Context();
        Assert.All(await db.Set<AttributionOutboxEvent>().ToArrayAsync(Ct), x => Assert.Equal("cancelled", x.State));
    }
    [Fact]
    public async Task ChangedPermissionRevisionCannotReviveUnobservedOldQueue()
    {
        var actor = accounts.Add();
        await Seed(actor: actor);
        accounts.Items[actor] = accounts.Items[actor] with
        {
            PreferenceRevision = "changed-without-dispatch"
        };
        await Run();
        Assert.Empty(transport.Requests);
        await using var db = database.Context();
        Assert.All(await db.Set<AttributionOutboxEvent>().ToArrayAsync(Ct), x => Assert.Equal("permission_changed", x.LastOutcomeCode));
    }
    [Fact]
    public async Task UnavailableAccountDefersAndRechecksInsteadOfSending()
    {
        var actor = accounts.Add();
        await Seed(actor: actor);
        accounts.Unavailable = true;
        await Run();
        Assert.Empty(transport.Requests);
        await using (var db = database.Context())
            Assert.All(await db.Set<AttributionOutboxEvent>().ToArrayAsync(Ct), x => { Assert.Equal("pending", x.State); Assert.Equal(0, x.TransportAttempts); });
        clock.Advance(TimeSpan.FromMinutes(1));
        accounts.Unavailable = false;
        await Run();
        Assert.Single(transport.Requests);
        Assert.Equal(1, transport.Requests[0].Attempt);
    }
    [Fact]
    public async Task RevocationAfterLeaseBeforeSendPreventsHttp()
    {
        var actor = accounts.Add();
        var seeded = await Seed(actor: actor);
        var lookup = new Mock<IAttributionAccountLookup>();
        lookup.Setup(x => x.GetAsync(actor, It.IsAny<CancellationToken>())).Returns(async () => { await using var db = database.Context(); await Core(db).RevokeObserverAsync(seeded.Token, Ct); return accounts.Items[actor]; });
        await Run(lookup.Object);
        Assert.Empty(transport.Requests);
    }
    [Fact]
    public async Task RevokeDuringHttpCannotBeOverwrittenByLateAck()
    {
        var seeded = await Seed();
        transport.Reply = async request => { await using var db = database.Context(); await Core(db).RevokeObserverAsync(seeded.Token, Ct); return AttributionTestTransport.Ack(request, "ok"); };
        await Run();
        Assert.Single(transport.Requests);
        await using var read = database.Context();
        Assert.All(await read.Set<AttributionOutboxEvent>().ToArrayAsync(Ct), x => { Assert.Equal("cancelled", x.State); Assert.Equal("{}", x.PayloadJson); });
    }
    [Fact]
    public async Task RevokedShareOwnerIsRedactedWithoutChangingRecipientSourceOrStoredSnapshot()
    {
        var owner = accounts.Add();
        var seeded = await Seed(1, shareOwner: owner);
        accounts.Items[owner] = accounts.Items[owner] with
        {
            AnalyticsEnabled = false
        };
        transport.Reply = request => Task.FromResult(AttributionTestTransport.Ack(request, "retry"));
        await Run();
        using var json = JsonDocument.Parse(Assert.Single(transport.Requests).Body);
        var properties = json.RootElement.GetProperty("batch")[0].GetProperty("properties");
        Assert.False(properties.TryGetProperty("share_id", out _));
        Assert.Equal("instagram", properties.GetProperty("acquisition_source").GetString());
        await using var db = database.Context();
        Assert.Contains("share_id", (await db.Set<AttributionOutboxEvent>().SingleAsync(Ct)).PayloadJson);
    }
    [Fact]
    public async Task SevenDayBudgetBecomesDeadLetterAndErasesPayload()
    {
        await Seed();
        clock.Advance(TimeSpan.FromDays(7));
        await Run();
        Assert.Empty(transport.Requests);
        await using var db = database.Context();
        Assert.All(await db.Set<AttributionOutboxEvent>().ToArrayAsync(Ct), x => { Assert.Equal("dead_letter", x.State); Assert.Equal("{}", x.PayloadJson); });
        var health = await new AttributionOutboxStore(db, clock).StatusAsync(Ct);
        Assert.Equal(0L, health.Pending); Assert.Equal(2L, health.DeadLetters); Assert.Null(health.OldestPendingAtUtc);

    }
    [Fact]
    public async Task ConcurrentWorkersLeaseDisjointBatchesOfAtMostFifty()
    {
        await Seed(75);
        await using var a = database.Context();
        await using var b = database.Context();
        var leases = await Task.WhenAll(new AttributionOutboxStore(a, clock).LeaseAsync(50, TimeSpan.FromMinutes(2), Ct), new AttributionOutboxStore(b, clock).LeaseAsync(50, TimeSpan.FromMinutes(2), Ct));
        Assert.All(leases, x => Assert.NotNull(x));
        var first = await new AttributionOutboxStore(a, clock).ReadAsync(leases[0]!, Ct);
        var second = await new AttributionOutboxStore(b, clock).ReadAsync(leases[1]!, Ct);
        Assert.InRange(first.Length, 1, 50);
        Assert.InRange(second.Length, 1, 50);
        Assert.Equal(75, first.Length + second.Length);
        Assert.Empty(first.Select(x => x.Id).Intersect(second.Select(x => x.Id)));
        var health = await new AttributionOutboxStore(a, clock).StatusAsync(Ct);
        Assert.Equal(75L, health.Pending); Assert.Equal(0L, health.DeadLetters); Assert.NotNull(health.OldestPendingAtUtc);
    }
    [Fact]
    public async Task ExpiredLeaseRecoversWithSameRequestIdAndFencesOldWorker()
    {
        await Seed(1);
        await using var db = database.Context();
        var store = new AttributionOutboxStore(db, clock);
        var old = await store.LeaseAsync(50, TimeSpan.FromMinutes(1), Ct);
        var id = (await store.ReadAsync(old!, Ct)).Single().Id;
        clock.Advance(TimeSpan.FromMinutes(2));
        var replacement = await store.LeaseAsync(50, TimeSpan.FromMinutes(2), Ct);
        Assert.Equal(old!.RequestId, replacement!.RequestId);
        Assert.NotEqual(old.Token, replacement.Token);
        await store.CompleteAsync(old, [new(id, "accepted", "ok")], Ct);
        Assert.Equal("pending", (await db.Set<AttributionOutboxEvent>().SingleAsync(Ct)).State);
        db.ChangeTracker.Clear();
        await store.CompleteAsync(replacement, [new(id, "accepted", "ok")], Ct);
        Assert.Equal("accepted", (await db.Set<AttributionOutboxEvent>().SingleAsync(Ct)).State);
    }
    [Fact]
    public async Task PermissionDeferredFirstSendDoesNotJoinAnAlreadySentRetryCohort()
    {
        var a = accounts.Add(); var b = accounts.Add(); await Seed(1, a); await Seed(1, b);
        var lookup = new Mock<IAttributionAccountLookup>();
        lookup.Setup(x => x.GetAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).Returns((Guid id, CancellationToken _) =>
            id == b ? throw new AttributionException("Unavailable.",503,"DEPENDENCY_UNAVAILABLE") : Task.FromResult<AttributionAccountDto?>(accounts.Items[id]));
        await Run(lookup.Object); Assert.Single(transport.Requests);
        await using (var read = database.Context()) Assert.Null((await read.Set<AttributionOutboxEvent>().SingleAsync(x => x.UserId == b, Ct)).RequestId);
        clock.Advance(TimeSpan.FromMinutes(1)); await Run(); Assert.Equal(2, transport.Requests.Count);
        Assert.NotEqual(transport.Requests[0].RequestId, transport.Requests[1].RequestId); Assert.All(transport.Requests, x => Assert.Equal(1,x.Attempt));
    }

}
