using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using JasperFx.CodeGeneration;
using System.Text.Json;
using CoffeePeek.Contract.Dtos.Attribution;
using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.Shops.Infrastructure.Attribution;
using CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;
using CoffeePeek.Shops.Infrastructure.Tests.Attribution;
using CoffeePeek.Shops.Persistance.Attribution;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Testing;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Options;
namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed partial class AttributionCoreLiveTests : IClassFixture<ShopsLiveDatabase>
{
    private readonly ShopsLiveDatabase fixture;
    private readonly AttributionTestAccounts accounts = new();
    private readonly AttributionTestDestinations destinations = new();
    private readonly AttributionSecrets secrets = new(new EphemeralDataProtectionProvider());
    private CancellationToken Ct => TestContext.Current.CancellationToken;
    public AttributionCoreLiveTests(ShopsLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }
    private AttributionStore Store(ShopsDbContext db, bool enabled = true) => new(db, accounts, destinations, secrets,
        Options.Create(new AttributionOptions { AnalyticsEnabled = enabled, GuestPlatforms = ["web", "android", "ios"] }), TimeProvider.System);
    private static AttributionCall Call(Guid? user = null, string? token = null, Guid? key = null) => new(user, key ?? Guid.NewGuid(), token);
    private static AttributionClientContext Context(Guid? user = null, string platform = "web") => new(platform, "test-1", "development",
        platform == "web" ? "browser_opt_in" : user.HasValue ? "account_preference" : "guest_opt_in", "acquisition-v1", user?.ToString() ?? Guid.NewGuid().ToString());
    private async Task<AttributionLinkDto> Link()
    {
        await using var db = fixture.Context();
        return (await Store(db).CreateLinkAsync(new("Test", new("home"), "instagram", "organic_social", "profile_bio"), Call(Guid.NewGuid()), Ct)).Data;
    }
    private async Task<AttributionTouchDto> Touch(AttributionLinkDto link, Guid? user = null, AttributionClientContext? context = null)
    {
        await using var db = fixture.Context();
        return (await Store(db).TouchAsync(new(1, Guid.NewGuid(), new("tracked_link", Code: link.Code), context ?? Context(user)), Call(user), Ct)).Data;
    }

    [Fact]
    public async Task ConcurrentSameKeyCreatesExactlyOneLinkAndAudit()
    {
        var actor = Guid.NewGuid();
        var key = Guid.NewGuid();
        var request = new AttributionCreateLinkRequest("Concurrent", new("home"), "threads", "organic_social", "post");
        async Task<AttributionResult<AttributionLinkDto>> Create()
        {
            await using var db = fixture.Context();
            return await Store(db).CreateLinkAsync(request, Call(actor, key: key), Ct);
        }
        var results = await Task.WhenAll(Create(), Create());
        Assert.Equal(results[0].Data.Id, results[1].Data.Id);
        Assert.Equal(new[] { 200, 201 }, results.Select(x => x.StatusCode).Order().ToArray());
        await using var read = fixture.Context();
        Assert.Equal(1, await read.Set<AcquisitionLink>().CountAsync(x => x.Id == results[0].Data.Id, Ct));
        Assert.Equal(1, await read.Set<AttributionAuditEntry>().CountAsync(x => x.ResourceId == results[0].Data.Id, Ct));
    }

    [Fact]
    public async Task ConflictingBodyCannotReuseIdempotencyKey()
    {
        var actor = Guid.NewGuid();
        var call = Call(actor);
        var request = new AttributionCreateLinkRequest("Original", new("home"), "threads", "organic_social", "post");
        await using (var first = fixture.Context())
            await Store(first).CreateLinkAsync(request, call, Ct);
        await using var second = fixture.Context();
        var error = await Assert.ThrowsAsync<AttributionException>(() => Store(second).CreateLinkAsync(request with { Title = "Changed" }, call, Ct));
        Assert.Equal(409, error.StatusCode);
    }

    [Fact]
    public async Task TouchReplayKeepsEvidenceAndEventIdsAndEncryptsSecrets()
    {
        var link = await Link();
        var call = Call();
        var request = new AttributionTouchRequest(1, Guid.NewGuid(), new("tracked_link", Code: link.Code), Context());
        AttributionTouchDto original;
        await using (var first = fixture.Context())
            original = (await Store(first).TouchAsync(request, call, Ct)).Data;
        await using var read = fixture.Context();
        var replay = await Store(read).TouchAsync(request, call, Ct);
        Assert.Equal(200, replay.StatusCode);
        Assert.Equal(original, replay.Data);
        Assert.Equal(1, await read.Set<AttributionClick>().CountAsync(x => x.Id == original.ClickId, Ct));
        var events = await read.Set<AttributionOutboxEvent>().Where(x => x.ObserverId == read.Set<AttributionTouch>().Where(t => t.Id == original.TouchId).Select(t => t.ObserverId).Single()).ToArrayAsync(Ct);
        Assert.Equal(2, events.Length);
        Assert.All(events, x => { Assert.DoesNotContain(original.Receipt, x.PayloadJson); Assert.DoesNotContain(original.ObserverToken, x.PayloadJson); Assert.Contains(x.Id.ToString(), x.PayloadJson); });
        var cached = await read.Set<AttributionIdempotencyRecord>().SingleAsync(x => x.RequestKey == call.IdempotencyKey, Ct);
        Assert.DoesNotContain(original.Receipt, cached.ProtectedResponse);
        Assert.DoesNotContain(original.ObserverToken, cached.ProtectedResponse);
    }

    [Fact]
    public async Task CampaignCodeReachesEveryEventAndPassesTheCaptureAllowlist()
    {
        var code = "test_" + Guid.NewGuid().ToString("N");
        AttributionLinkDto link;
        await using (var db = fixture.Context())
        {
            var campaign = (await Store(db).CreateCampaignAsync(new(code, "Test campaign"), Call(Guid.NewGuid()), Ct)).Data;
            link = (await Store(db).CreateLinkAsync(new("Ad", new("home"), "instagram", "paid_social", "ad", CampaignId: campaign.Id), Call(Guid.NewGuid()), Ct)).Data;
        }
        var actor = accounts.Add();
        var touch = await Touch(link);
        await using (var db = fixture.Context())
            await Store(db).ClaimAsync(new(1, touch.Receipt, Context(actor)), Call(actor, touch.ObserverToken), Ct);
        await using var read = fixture.Context();
        var observer = await read.Set<AttributionTouch>().Where(x => x.Id == touch.TouchId).Select(x => x.ObserverId).SingleAsync(Ct);
        var events = await read.Set<AttributionOutboxEvent>().Where(x => x.ObserverId == observer).ToArrayAsync(Ct);
        Assert.Equal(["acquisition_touch_observed", "attribution_attached", "link_opened"], events.Select(x => x.Event).Order());
        Assert.All(events, x =>
        {
            var item = new AttributionDeliveryItem(x.Id, x.UserId, x.UserId, x.ObserverId, true, x.Event, x.PermissionBasis, x.PermissionRevision, x.PayloadJson, x.OccurredAtUtc, x.CreatedAtUtc, 0);
            Assert.True(AttributionCapturePayload.TryRead(item, out var payload));
            Assert.Equal(code, payload!["properties"]!["campaign_code"]!.GetValue<string>());
        });
    }

    [Fact]
    public async Task CompetingAccountsCannotClaimSameReceipt()
    {
        var touch = await Touch(await Link());
        var a = accounts.Add();
        var b = accounts.Add();
        async Task<(Guid Actor, AttributionException? Error)> Claim(Guid actor)
        {
            await using var db = fixture.Context();
            try
            {
                await Store(db).ClaimAsync(new(1, touch.Receipt, Context(actor)), Call(actor, touch.ObserverToken), Ct);
                return (actor, null);
            }
            catch (AttributionException e) { return (actor, e); }
        }
        var results = await Task.WhenAll(Claim(a), Claim(b));
        var winner = Assert.Single(results.Where(x => x.Error is null)).Actor;
        Assert.Equal(409, Assert.Single(results.Where(x => x.Error is not null)).Error!.StatusCode);
        await using var read = fixture.Context();
        Assert.Equal(winner, (await read.Set<AttributionTouch>().SingleAsync(x => x.Id == touch.TouchId, Ct)).UserId);
        Assert.Equal(1, await read.Set<AccountAttribution>().CountAsync(x => x.UserId == a || x.UserId == b, Ct));
    }

    [Fact]
    public async Task BoundObserverProtectsAllItsUnclaimedReceipts()
    {
        var context = Context();
        var first = await Touch(await Link(), context: context);
        AttributionTouchDto second;
        await using (var db = fixture.Context())
            second = (await Store(db).TouchAsync(new(1, Guid.NewGuid(), new("external", LandingPath: "/"), context), Call(token: first.ObserverToken), Ct)).Data;
        var a = accounts.Add();
        var b = accounts.Add();
        await using (var db = fixture.Context())
            await Store(db).ClaimAsync(new(1, first.Receipt, Context(a)), Call(a, first.ObserverToken), Ct);
        var bObserver = await Touch(await Link(), b);
        await using var attempt = fixture.Context();
        var error = await Assert.ThrowsAsync<AttributionException>(() => Store(attempt).ClaimAsync(new(1, second.Receipt, Context(b)), Call(b, bObserver.ObserverToken), Ct));
        Assert.Equal("ATTRIBUTION_ALREADY_CLAIMED", error.ErrorCode);
    }

    [Fact]
    public async Task RevocationCancelsPendingEventsAndBlocksCachedResponse()
    {
        var link = await Link();
        var request = new AttributionTouchRequest(1, Guid.NewGuid(), new("tracked_link", Code: link.Code), Context());
        var call = Call();
        AttributionTouchDto touch;
        await using (var db = fixture.Context())
            touch = (await Store(db).TouchAsync(request, call, Ct)).Data;
        await using (var db = fixture.Context())
            await Store(db).RevokeObserverAsync(touch.ObserverToken, Ct);
        await using var read = fixture.Context();
        var error = await Assert.ThrowsAsync<AttributionException>(() => Store(read).TouchAsync(request, call, Ct));
        Assert.Equal("OBSERVER_REVOKED", error.ErrorCode);
        var observer = await read.Set<AttributionObserver>().SingleAsync(x => x.TokenHash == AttributionSecrets.Hash(touch.ObserverToken), Ct);
        Assert.False(await read.Set<AttributionOutboxEvent>().AnyAsync(x => x.ObserverId == observer.Id && x.State == "pending", Ct));
    }

    [Fact]
    public async Task FunctionalLinksAndDownloadsWorkWithAnalyticsDisabled()
    {
        var link = await Link();
        await using var db = fixture.Context();
        var store = Store(db, enabled: false);
        Assert.Equal("/", (await store.ResolveAsync(link.Code, Ct)).CanonicalPath);
        var result = await store.DownloadAsync(new(1, "google_play", link.Code), Call(), Ct);
        Assert.StartsWith("/download/android?handoff=", result.Data.DownloadPath);
        var token = Uri.UnescapeDataString(result.Data.DownloadPath.Split("handoff=")[1]);
        Assert.Contains("referrer=cp_handoff", await store.ApplyDownloadHandoffAsync("android", token, "https://play.google.com/store/apps/details?id=test", Ct));
        var error = await Assert.ThrowsAsync<AttributionException>(() => store.TouchAsync(new(1, Guid.NewGuid(), new("tracked_link", Code: link.Code), Context()), Call(), Ct));
        Assert.Equal(403, error.StatusCode);
        Assert.False(await db.Set<AttributionClick>().AnyAsync(x => x.LinkId == link.Id, Ct));
    }

    [Fact]
    public async Task UnknownTouchDoesNotOverwriteKnownAccountSource()
    {
        var actor = accounts.Add();
        var known = await Touch(await Link(), actor);
        var context = Context(actor);
        await using (var db = fixture.Context())
            await Store(db).ClaimAsync(new(1, known.Receipt, context), Call(actor, known.ObserverToken), Ct);
        AttributionTouchDto unknown;
        await using (var db = fixture.Context())
            unknown = (await Store(db).TouchAsync(new(1, Guid.NewGuid(), new("external", LandingPath: "/"), context), Call(actor, known.ObserverToken), Ct)).Data;
        await using (var db = fixture.Context())
            await Store(db).ClaimAsync(new(1, unknown.Receipt, context), Call(actor, known.ObserverToken), Ct);
        await using var read = fixture.Context();
        var state = await read.Set<AccountAttribution>().SingleAsync(x => x.UserId == actor, Ct);
        Assert.Equal(known.TouchId, state.FirstKnownTouchId);
        Assert.Equal(known.TouchId, state.LastNonDirectTouchId);
    }

    [Fact]
    public async Task SelfReferralIsIgnored()
    {
        var actor = accounts.Add();
        AttributionLinkDto link;
        await using (var db = fixture.Context())
            link = (await Store(db).CreateShareAsync(new(new("home"), "profile"), Call(actor), Ct)).Data;
        var touch = await Touch(link, actor);
        await using var read = fixture.Context();
        var claim = await Store(read).ClaimAsync(new(1, touch.Receipt, Context(actor)), Call(actor, touch.ObserverToken), Ct);
        Assert.Equal("ignored_self_referral", claim.Data.Status);
        Assert.False(await read.Set<AccountAttribution>().AnyAsync(x => x.UserId == actor, Ct));
    }

    [Fact]
    public async Task DuplicateInstallationWithNewRequestKeyDoesNotDuplicateEvent()
    {
        var actor = accounts.Add();
        var context = Context(actor, "android");
        var touch = await Touch(await Link(), actor, context);
        var request = new AttributionInstallationRequest(1, Guid.NewGuid(), "android", "google_play", true, context, touch.Receipt);
        Guid row;
        await using (var db = fixture.Context())
            row = (await Store(db).InstallationAsync(request, Call(actor, touch.ObserverToken), Ct)).Data.InstallationObservationId;
        await using var read = fixture.Context();
        var repeat = await Store(read).InstallationAsync(request, Call(actor, touch.ObserverToken), Ct);
        Assert.Equal(200, repeat.StatusCode);
        Assert.Equal(row, repeat.Data.InstallationObservationId);
        Assert.Equal(1, await read.Set<AttributionOutboxEvent>().CountAsync(x => x.DeduplicationKey == "installation:" + row, Ct));
    }

    [Fact]
    public async Task TrackingSwitchPreservesFunctionalResolutionAndRevisionGuard()
    {
        var link = await Link();
        var patch = new AttributionPatchLinkRequest { TrackingEnabled = JsonSerializer.SerializeToElement(false) };
        await using (var db = fixture.Context())
            await Store(db).PatchLinkAsync(link.Id, patch, link.Revision, Guid.NewGuid(), Ct);
        await using var read = fixture.Context();
        Assert.False((await Store(read).ResolveAsync(link.Code, Ct)).TrackingEnabled);
        var error = await Assert.ThrowsAsync<AttributionException>(() => Store(read).PatchLinkAsync(link.Id, patch, link.Revision, Guid.NewGuid(), Ct));
        Assert.Equal(412, error.StatusCode);
        Assert.Equal(403, (await Assert.ThrowsAsync<AttributionException>(() => Store(read).TouchAsync(new(1, Guid.NewGuid(), new("tracked_link", Code: link.Code), Context()), Call(), Ct))).StatusCode);
    }

    [Fact]
    public async Task MissingOrUnavailableAccountPermissionFailsClosed()
    {
        var actor = accounts.Add(false);
        var link = await Link();
        var request = new AttributionTouchRequest(1, Guid.NewGuid(), new("tracked_link", Code: link.Code), Context(actor));
        await using (var db = fixture.Context())
            Assert.Equal(403, (await Assert.ThrowsAsync<AttributionException>(() => Store(db).TouchAsync(request, Call(actor), Ct))).StatusCode);
        accounts.Unavailable = true;
        await using var read = fixture.Context();
        Assert.Equal(503, (await Assert.ThrowsAsync<AttributionException>(() => Store(read).TouchAsync(request, Call(actor), Ct))).StatusCode);
        Assert.False(await read.Set<AttributionClick>().AnyAsync(x => x.LinkId == link.Id, Ct));
    }

    [Fact]
    public async Task AccountDeletionErasesIdentityAndEvidenceAndRevokesCapabilities()
    {
        var actor = accounts.Add();
        var touch = await Touch(await Link(), actor);
        await using (var db = fixture.Context())
            await Store(db).ClaimAsync(new(1, touch.Receipt, Context(actor)), Call(actor, touch.ObserverToken), Ct);
        await using (var db = fixture.Context())
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            await Store(db).DeleteAccountAsync(actor, Ct);
            await tx.CommitAsync(Ct);
        }
        await using var read = fixture.Context();
        Assert.False(await read.Set<AttributionTouch>().AnyAsync(x => x.Id == touch.TouchId, Ct));
        Assert.False(await read.Set<AccountAttribution>().AnyAsync(x => x.UserId == actor, Ct));
        Assert.False(await read.Set<AttributionOutboxEvent>().AnyAsync(x => x.UserId == actor, Ct));
        var observer = await read.Set<AttributionObserver>().SingleAsync(x => x.TokenHash == AttributionSecrets.Hash(touch.ObserverToken), Ct);
        Assert.NotNull(observer.RevokedAtUtc);
        Assert.Null(observer.UserId);
        Assert.Equal("", observer.SdkDistinctId);
    }

    [Theory]
    [InlineData("claim")]
    [InlineData("touch")]
    [InlineData("installation")]
    [InlineData("share")]
    [InlineData("patch")]
    public async Task WriteThatWaitsForAccountCleanup_IsRejectedAndLeavesNothing(string area)
    {
        var actor = accounts.Add();
        var link = await Link();
        var guest = await Touch(link);
        var own = await Touch(link, actor, Context(actor, "android"));
        await using var cleaner = fixture.Context();
        await using var cleaning = await cleaner.Database.BeginTransactionAsync(Ct);
        await Store(cleaner).DeleteAccountAsync(actor, Ct);

        await using var writer = fixture.Context();
        var writing = Write(Store(writer));
        await LivePostgresServer.WaitForAdvisoryWaitersAsync(fixture.ConnectionString, LockKey("account:" + actor), 1, Ct);
        await cleaning.CommitAsync(Ct);

        Assert.Equal("ACCOUNT_DELETED", (await Assert.ThrowsAsync<AttributionException>(() => writing)).ErrorCode);
        Assert.False(await HasTraces(actor));

        Task Write(AttributionStore store) => area switch
        {
            "claim" => store.ClaimAsync(new(1, guest.Receipt, Context(actor)), Call(actor, guest.ObserverToken), Ct),
            "touch" => store.TouchAsync(new(1, Guid.NewGuid(), new("tracked_link", Code: link.Code), Context(actor)), Call(actor), Ct),
            "installation" => store.InstallationAsync(new(1, Guid.NewGuid(), "android", "google_play", true, Context(actor, "android")), Call(actor, own.ObserverToken), Ct),
            "share" => store.CreateShareAsync(new(new("home"), "profile"), Call(actor), Ct),
            _ => store.PatchLinkAsync(link.Id, new() { Title = JsonSerializer.SerializeToElement("Late") }, link.Revision, actor, Ct)
        };
    }

    [Fact]
    public async Task ClaimThatCommitsDuringAccountCleanup_IsErased()
    {
        var actor = accounts.Add();
        var guest = await Touch(await Link());
        await using var holder = fixture.Context();
        await using var holding = await holder.Database.BeginTransactionAsync(Ct);
        var receipt = LockKey("receipt:" + AttributionSecrets.Hash(guest.Receipt));
        await holder.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({receipt})", Ct);
        await using var writer = fixture.Context();
        var writing = Store(writer).ClaimAsync(new(1, guest.Receipt, Context(actor)), Call(actor, guest.ObserverToken), Ct);
        await LivePostgresServer.WaitForAdvisoryWaitersAsync(fixture.ConnectionString, receipt, 1, Ct);

        await using var cleaner = fixture.Context();
        await using var cleaning = await cleaner.Database.BeginTransactionAsync(Ct);
        var cleanup = Store(cleaner).DeleteAccountAsync(actor, Ct);
        await LivePostgresServer.WaitForAdvisoryWaitersAsync(fixture.ConnectionString, LockKey("account:" + actor), 1, Ct);
        await holding.CommitAsync(Ct);
        await writing;
        Assert.True(await HasTraces(actor));
        await cleanup;
        await cleaning.CommitAsync(Ct);

        Assert.False(await HasTraces(actor));
    }

    private static long LockKey(string name) => System.Buffers.Binary.BinaryPrimitives.ReadInt64BigEndian(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("coffeepeek-attribution:" + name)));

    private async Task<bool> HasTraces(Guid user)
    {
        await using var db = fixture.Context();
        return await db.Set<AttributionTouch>().AnyAsync(x => x.UserId == user, Ct) || await db.Set<AccountAttribution>().AnyAsync(x => x.UserId == user, Ct)
            || await db.Set<AttributionObserver>().AnyAsync(x => x.UserId == user, Ct) || await db.Set<AttributionInstallation>().AnyAsync(x => x.UserId == user, Ct)
            || await db.Set<AttributionOutboxEvent>().AnyAsync(x => x.UserId == user, Ct) || await db.Set<AttributionAuditEntry>().AnyAsync(x => x.ActorId == user, Ct)
            || await db.Set<AcquisitionShare>().AnyAsync(x => x.OwnerUserId == user, Ct);
    }

    [Fact]
    public async Task ModelMatchesMigrationAndFunctionalResolveRechecksVisibility()
    {
        await using var db = fixture.Context();
        Assert.False(db.Database.HasPendingModelChanges());
        var link = await Link();
        destinations.Available = false;
        Assert.Single((await Store(db).LinksAsync(new()
        {
            PageSize = 100
        }, Ct)).Items.Where(x => x.Id == link.Id));
        Assert.Equal(404, (await Assert.ThrowsAsync<AttributionException>(() => Store(db).ResolveAsync(link.Code, Ct))).StatusCode);
    }
    [Fact]
    public async Task HandoffCorrelatesClickWithoutAliasingDifferentObservers()
    {
        var link = await Link();
        var guest = await Touch(link);
        AttributionDownloadDto download;
        await using (var db = fixture.Context())
            download = (await Store(db).DownloadAsync(new(1, "google_play", link.Code, guest.Receipt), Call(), Ct)).Data;
        var token = Uri.UnescapeDataString(download.DownloadPath.Split("handoff=")[1]);
        var actor = accounts.Add();
        var context = Context(actor, "android");
        AttributionTouchDto recovered;
        await using (var db = fixture.Context())
            recovered = (await Store(db).TouchAsync(new(1, Guid.NewGuid(), new("handoff", HandoffToken: token, Transport: "play_referrer"), context), Call(actor), Ct)).Data;
        Assert.Equal(guest.ClickId, recovered.ClickId);
        Assert.NotEqual(guest.ObserverToken, recovered.ObserverToken);
        await using var read = fixture.Context();
        Assert.Equal(1, await read.Set<AttributionClick>().CountAsync(x => x.LinkId == link.Id, Ct));
        var events = await read.Set<AttributionOutboxEvent>().Where(x => x.DeduplicationKey == "touch:" + recovered.TouchId || x.DeduplicationKey == "touch:" + guest.TouchId || x.DeduplicationKey == "click:" + guest.ClickId).ToArrayAsync(Ct);
        Assert.Equal(3, events.Length);
        Assert.Single(events.Where(x => x.Event == "link_opened"));
        Assert.DoesNotContain(events, x => x.Event == "$create_alias" || x.Event == "$identify");
        Assert.Null((await read.Set<AttributionTouch>().SingleAsync(x => x.Id == guest.TouchId, Ct)).UserId);
    }

    [Fact]
    public async Task ExpiredObserverCanBeRevokedButCannotStartNewObservation()
    {
        var link = await Link();
        var guest = await Touch(link);
        var context = Context();
        await using (var db = fixture.Context())
            await db.Set<AttributionObserver>().Where(x => x.TokenHash == AttributionSecrets.Hash(guest.ObserverToken)).ExecuteUpdateAsync(p => p.SetProperty(x => x.AllowedUntilUtc, DateTimeOffset.UtcNow.AddSeconds(-1)), Ct);
        await using (var db = fixture.Context())
            Assert.Equal("OBSERVER_EXPIRED", (await Assert.ThrowsAsync<AttributionException>(() => Store(db).TouchAsync(new(1, Guid.NewGuid(), new("tracked_link", Code: link.Code), context), Call(token: guest.ObserverToken), Ct))).ErrorCode);
        await using (var db = fixture.Context())
            await Store(db).RevokeObserverAsync(guest.ObserverToken, Ct);
    }

    [Fact]
    public async Task TamperedHandoffCannotCreateObservation()
    {
        var actor = accounts.Add();
        var link = await Link();
        await using var db = fixture.Context();
        var error = await Assert.ThrowsAsync<AttributionException>(() => Store(db).TouchAsync(new(1, Guid.NewGuid(), new("handoff", HandoffToken: "not-a-protected-token", Transport: "play_referrer"), Context(actor, "android")), Call(actor), Ct));
        Assert.Equal(400, error.StatusCode);
        Assert.False(await db.Set<AttributionObserver>().AnyAsync(x => x.UserId == actor, Ct));
    }

    [Fact]
    public async Task MessageBusReturnsOnlyAfterStoreCommitAndReplayUsesSameLink()
    {
        using var host = Host.CreateDefaultBuilder().ConfigureServices(services =>
        {
            services.AddScoped(_ => fixture.Context());
            services.AddScoped<IAttributionStore>(sp => Store(sp.GetRequiredService<ShopsDbContext>()));
        }).UseWolverine(options =>
        {
            options.ApplicationAssembly = typeof(AttributionCoreLiveTests).Assembly;
            options.Discovery.DisableConventionalDiscovery();
            options.Discovery.IncludeType(typeof(CreateLinkAttributionCommandHandler));
            options.CodeGeneration.AlwaysUseServiceLocationFor(typeof(IAttributionStore));
            options.UseRuntimeCompilation();
            options.CodeGeneration.TypeLoadMode = TypeLoadMode.Auto;
            options.UseEntityFrameworkCoreTransactions();
            options.Policies.AutoApplyTransactions();
        }).Build();
        await host.StartAsync(Ct);
        try
        {
            var message = new CreateLinkAttributionCommand(new("Bus commit", new("home"), "threads", "organic_social", "post"), Call(Guid.NewGuid()));
            var bus = host.Services.GetRequiredService<IMessageBus>();
            var first = await bus.InvokeAsync<AttributionResult<AttributionLinkDto>>(message, Ct);
            await using var read = fixture.Context();
            Assert.True(await read.Set<AcquisitionLink>().AnyAsync(x => x.Id == first.Data.Id, Ct));
            var replay = await bus.InvokeAsync<AttributionResult<AttributionLinkDto>>(message, Ct);
            Assert.Equal(200, replay.StatusCode);
            Assert.Equal(first.Data.Id, replay.Data.Id);
        }
        finally { await host.StopAsync(CancellationToken.None); }
    }

}
