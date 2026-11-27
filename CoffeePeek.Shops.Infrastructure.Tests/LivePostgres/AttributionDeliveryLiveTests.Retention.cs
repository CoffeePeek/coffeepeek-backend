using System.Text.Json;
using System.Text.Json.Nodes;
using CoffeePeek.Contract.Dtos.Attribution;
using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;
using CoffeePeek.Shops.Persistance.Attribution;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Options;
namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

public sealed partial class AttributionDeliveryLiveTests
{
    private async Task<int> Retain(int batchSize = 500)
    {
        await using var db = database.Context();
        return await new AttributionRetentionStore(db, clock, Options.Create(collection)).RunBatchAsync(batchSize, Ct);
    }
    private AttributionTouch Evidence(Guid observer, DateTimeOffset occurred, Guid? actor = null) => new()
    {
        ObserverId = observer,
        UserId = actor,
        ObservationId = Guid.NewGuid(),
        ReceiptHash = AttributionSecrets.Hash(AttributionSecrets.Token()),
        ReceiptExpiresAtUtc = occurred.AddDays(30),
        ObservedAtUtc = occurred,
        ReceivedAtUtc = occurred,
        SourceJson = "{\"source\":\"instagram\",\"medium\":\"organic_social\",\"placement\":\"profile_bio\"}",
        Method = "tracked_link"
    };
    [Fact]
    public async Task RetentionErasesNinetyDayObserverDataWithoutDroppingThirteenMonthInstallation()
    {
        var actor = accounts.Add();
        var seeded = await Seed(0, actor);
        Guid touchId;
        Guid installationId;
        await using (var db = database.Context())
        {
            var observer = await db.Set<AttributionObserver>().SingleAsync(Ct);
            observer.CreatedAtUtc = clock.Now.AddDays(-95);
            observer.AllowedUntilUtc = clock.Now.AddDays(-94);
            var touch = Evidence(seeded.Observer, clock.Now.AddDays(-95), actor);
            touchId = touch.Id;
            db.Add(touch);
            db.Add(new AccountAttribution { UserId = actor, FirstKnownTouchId = touch.Id, LastNonDirectTouchId = touch.Id, UpdatedAtUtc = clock.Now.AddDays(-95) });
            var installation = new AttributionInstallation
            {
                ObserverId = seeded.Observer,
                UserId = actor,
                TouchId = touch.Id,
                InstallationId = Guid.NewGuid(),
                Platform = "android",
                InstallChannel = "google_play",
                FirstRunObserved = true,
                ObservedAtUtc = clock.Now.AddDays(-95)
            };
            installationId = installation.Id;
            db.Add(installation);
            await db.SaveChangesAsync(Ct);
        }
        await Retain();
        string frozen;
        await using (var db = database.Context())
        {
            Assert.False(await db.Set<AttributionTouch>().AnyAsync(x => x.Id == touchId, Ct));
            var installation = await db.Set<AttributionInstallation>().SingleAsync(x => x.Id == installationId, Ct);
            Assert.Null(installation.TouchId);
            var observer = await db.Set<AttributionObserver>().SingleAsync(Ct);
            Assert.Null(observer.UserId);
            Assert.Equal("", observer.SdkDistinctId);
            Assert.Equal("{}", observer.ContextJson);
            Assert.NotNull(observer.RevokedAtUtc);
            Assert.NotEqual(AttributionSecrets.Hash(seeded.Token), observer.TokenHash);
            var attribution = await db.Set<AccountAttribution>().SingleAsync(Ct);
            Assert.Null(attribution.FirstKnownTouchId);
            Assert.Null(attribution.LastNonDirectTouchId);
            frozen = attribution.FirstKnownSnapshotJson!;
            Assert.Contains("instagram", frozen);
            Assert.DoesNotContain("observer", frozen, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("sdk", frozen, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(touchId.ToString(), frozen);
        }
        // A later known claim must not replace the retained original first source.
        await using (var db = database.Context())
        {
            var core = Core(db);
            var link = (await core.CreateLinkAsync(new("Later", new("home"), "threads", "organic_social", "post"), new(actor, Guid.NewGuid()), Ct)).Data;
            var context = new AttributionClientContext("web", "1.0.0", "development", "browser_opt_in", "acquisition-v1", actor.ToString());
            var touch = (await core.TouchAsync(new(1, Guid.NewGuid(), new("tracked_link", Code: link.Code), context), new(actor, Guid.NewGuid()), Ct)).Data;
            await core.ClaimAsync(new(1, touch.Receipt, context), new(actor, Guid.NewGuid(), touch.ObserverToken), Ct);
        }
        await using var read = database.Context();
        Assert.Equal(frozen, (await read.Set<AccountAttribution>().SingleAsync(Ct)).FirstKnownSnapshotJson);
    }
    [Fact]
    public async Task ReceiptAndReplaySecretsAreErasedAtTheirOwnExpiryWhileTombstonesRemain()
    {
        var seeded = await Seed(0);
        Guid expired;
        Guid fresh;
        await using (var db = database.Context())
        {
            var old = Evidence(seeded.Observer, clock.Now.AddDays(-31));
            var current = Evidence(seeded.Observer, clock.Now);
            expired = old.Id;
            fresh = current.Id;
            db.AddRange(old, current);
            db.Add(new AttributionIdempotencyRecord { ScopeHash = AttributionSecrets.Hash("expired"), RequestKey = Guid.NewGuid(), RequestHash = AttributionSecrets.Hash("body"), ProtectedResponse = "encrypted-old-response", StatusCode = 201, CreatedAtUtc = clock.Now.AddDays(-2), ExpiresAtUtc = clock.Now.AddDays(-1) });
            db.Add(new AttributionIdempotencyRecord { ScopeHash = AttributionSecrets.Hash("valid"), RequestKey = Guid.NewGuid(), RequestHash = AttributionSecrets.Hash("body"), ProtectedResponse = "encrypted-valid-response", StatusCode = 201, CreatedAtUtc = clock.Now, ExpiresAtUtc = clock.Now.AddDays(1) });
            await db.SaveChangesAsync(Ct);
        }
        await Retain();
        await using var read = database.Context();
        Assert.Null((await read.Set<AttributionTouch>().SingleAsync(x => x.Id == expired, Ct)).ReceiptHash);
        Assert.NotNull((await read.Set<AttributionTouch>().SingleAsync(x => x.Id == fresh, Ct)).ReceiptHash);
        Assert.Equal("", (await read.Set<AttributionIdempotencyRecord>().SingleAsync(x => x.ScopeHash == AttributionSecrets.Hash("expired"), Ct)).ProtectedResponse);
        Assert.Equal("encrypted-valid-response", (await read.Set<AttributionIdempotencyRecord>().SingleAsync(x => x.ScopeHash == AttributionSecrets.Hash("valid"), Ct)).ProtectedResponse);
    }
    [Fact]
    public async Task ThirteenMonthsUsesCalendarMonthsAndDeletesAtExactBoundary()
    {
        clock.Now = new DateTimeOffset(2027, 3, 31, 12, 0, 0, TimeSpan.Zero);
        var seeded = await Seed(0);
        var cutoff = clock.Now.AddMonths(-13);
        Assert.Equal(28, cutoff.Day);
        await using (var db = database.Context())
        {
            foreach (var occurred in new[] { cutoff.AddSeconds(-1), cutoff, cutoff.AddSeconds(1) })
            {
                db.Add(new AttributionInstallation { ObserverId = seeded.Observer, InstallationId = Guid.NewGuid(), Platform = "ios", InstallChannel = "app_store", ObservedAtUtc = occurred });
                db.Add(new AttributionConversionSnapshot { UserId = Guid.NewGuid(), BusinessFactKeyHash = AttributionSecrets.Hash(Guid.NewGuid().ToString()), ConversionKind = "registration", OccurredAtUtc = occurred, SnapshotJson = "{}" });
            }
            await db.SaveChangesAsync(Ct);
        }
        await Retain();
        await using var read = database.Context();
        Assert.Equal(cutoff.AddSeconds(1), (await read.Set<AttributionInstallation>().SingleAsync(Ct)).ObservedAtUtc);
        Assert.Equal(cutoff.AddSeconds(1), (await read.Set<AttributionConversionSnapshot>().SingleAsync(Ct)).OccurredAtUtc);
    }
    [Fact]
    public async Task RetentionBoundsEachPageAndRunsWithCollectionAndDeliveryDisabled()
    {
        await Seed(11);
        collection.AnalyticsEnabled = false;
        delivery.Enabled = false;
        Assert.True(await Retain(3) > 0);
        await using (var db = database.Context())
        {
            Assert.Equal(3, await db.Set<AttributionOutboxEvent>().CountAsync(x => x.State == "cancelled", Ct));
            Assert.Equal(8, await db.Set<AttributionOutboxEvent>().CountAsync(x => x.State == "pending", Ct));
        }
        for (var i = 0; i < 5 && await Retain(3) > 0; i++)
        {
        }
        await using var read = database.Context();
        Assert.False(await read.Set<AttributionOutboxEvent>().AnyAsync(x => x.State == "pending", Ct));
        Assert.Empty(transport.Requests);
    }
    [Fact]
    public async Task RetentionExpiresLeasedWorkAndLateWorkerCannotResurrectIt()
    {
        var seeded = await Seed(1);
        await using var db = database.Context();
        var store = new AttributionOutboxStore(db, clock);
        var lease = await store.LeaseAsync(50, TimeSpan.FromMinutes(2), Ct);
        await db.Set<AttributionOutboxEvent>().ExecuteUpdateAsync(s => s.SetProperty(x => x.CreatedAtUtc, clock.Now.AddDays(-8)), Ct);
        await Retain();
        await store.CompleteAsync(lease!, [new(seeded.Events[0], "accepted", "ok")], Ct);
        var row = await db.Set<AttributionOutboxEvent>().SingleAsync(Ct);
        Assert.Equal("dead_letter", row.State);
        Assert.Equal("{}", row.PayloadJson);
    }
    [Fact]
    public async Task TerminalReceiptsUseNinetyDaysAndNeverKeepPayload()
    {
        var seeded = await Seed(4);
        await using (var db = database.Context())
        {
            var rows = await db.Set<AttributionOutboxEvent>().OrderBy(x => x.Id).ToArrayAsync(Ct);
            for (var i = 0; i < rows.Length; i++)
            {
                rows[i].State = i < 2 ? "accepted" : "dropped";
                rows[i].CreatedAtUtc = clock.Now.AddDays(-95);
                rows[i].CompletedAtUtc = i == 0 ? clock.Now.AddDays(-89) : clock.Now.AddDays(-90);
            }
            await db.SaveChangesAsync(Ct);
        }
        await Retain();
        await using var read = database.Context();
        var receipt = await read.Set<AttributionOutboxEvent>().SingleAsync(Ct);
        Assert.Equal("accepted", receipt.State);
        Assert.Equal("{}", receipt.PayloadJson);
    }
    [Fact]
    public async Task ChangedPreferenceRequiresNewObserverEvenWhenReplayingOldResult()
    {
        var actor = accounts.Add();
        await using var db = database.Context();
        var core = Core(db);
        var context = new AttributionClientContext("web", "1.0.0", "development", "browser_opt_in", "acquisition-v1", actor.ToString());
        var request = new AttributionTouchRequest(1, Guid.NewGuid(), new("external", LandingPath: "/"), context);
        var call = new AttributionCall(actor, Guid.NewGuid());
        var touch = (await core.TouchAsync(request, call, Ct)).Data;
        accounts.Items[actor] = accounts.Items[actor] with
        {
            PreferenceRevision = "new-permission"
        };
        Assert.Equal("OBSERVER_EXPIRED", (await Assert.ThrowsAsync<AttributionException>(() => core.TouchAsync(request, call, Ct))).ErrorCode);
        Assert.Equal("OBSERVER_EXPIRED", (await Assert.ThrowsAsync<AttributionException>(() => core.TouchAsync(request with { ObservationId = Guid.NewGuid() }, new(actor, Guid.NewGuid(), touch.ObserverToken), Ct))).ErrorCode);
    }
    [Fact]
    public async Task UnsafePropertyNeverLeavesOutbox()
    {
        await Seed(1);
        await using (var db = database.Context())
        {
            var row = await db.Set<AttributionOutboxEvent>().SingleAsync(Ct);
            var json = JsonNode.Parse(row.PayloadJson)!;
            json["properties"]!["email"] = "must-not-export@example.test";
            row.PayloadJson = json.ToJsonString();
            await db.SaveChangesAsync(Ct);
        }
        await Run();
        Assert.Empty(transport.Requests);
        await using var read = database.Context();
        var dropped = await read.Set<AttributionOutboxEvent>().SingleAsync(Ct);
        Assert.Equal("invalid_payload", dropped.LastOutcomeCode);
        Assert.Equal("{}", dropped.PayloadJson);
    }
}
