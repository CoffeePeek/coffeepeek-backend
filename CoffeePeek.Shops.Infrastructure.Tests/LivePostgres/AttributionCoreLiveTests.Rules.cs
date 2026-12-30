using CoffeePeek.Contract.Dtos.Attribution;
using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;
using CoffeePeek.Shops.Infrastructure.Attribution;
using CoffeePeek.Shops.Persistance.Attribution;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

public sealed partial class AttributionCoreLiveTests
{
    private async Task<T> InStore<T>(Func<AttributionStore, Task<T>> action)
    {
        await using var db = fixture.Context();
        return await action(Store(db));
    }

    private static async Task<int?> Rejected(Func<Task> action) => (await Assert.ThrowsAsync<AttributionException>(action)).StatusCode;

    private static async Task<AttributionOutboxEvent[]> Events(ShopsDbContext db, Guid touch, CancellationToken ct)
    {
        var observer = await db.Set<AttributionTouch>().Where(x => x.Id == touch).Select(x => x.ObserverId).SingleAsync(ct);
        return await db.Set<AttributionOutboxEvent>().AsNoTracking().Where(x => x.ObserverId == observer).ToArrayAsync(ct);
    }

    private static string? Property(AttributionOutboxEvent x, string name)
    {
        var item = new AttributionDeliveryItem(x.Id, x.UserId, x.UserId, x.ObserverId, true, x.Event, x.PermissionBasis, x.PermissionRevision, x.PayloadJson, x.OccurredAtUtc, x.CreatedAtUtc, 0);
        Assert.True(AttributionCapturePayload.TryRead(item, out var payload));
        return payload!["properties"]![name]?.ToString();
    }

    private async Task<string> Handoff(string channel, string? code = null, string? receipt = null)
    {
        var download = (await InStore(x => x.DownloadAsync(new(1, channel, code, receipt), Call(), Ct))).Data;
        return Uri.UnescapeDataString(download.DownloadPath.Split("handoff=")[1]);
    }

    [Theory]
    [InlineData("2.4.2", "2.4.2")]
    [InlineData("2.4.2 (3575)", "2.4.2-3575")]
    [InlineData("2.4.2-debug+3575", "2.4.2-debug+3575")]
    [InlineData("  2.4.2+3575 ", "2.4.2+3575")]
    public async Task AcceptedAppVersion_ReachesTheSender(string sent, string stored)
    {
        var touch = await Touch(await Link(), context: Context() with { AppVersion = sent });
        await using var db = fixture.Context();
        Assert.All(await Events(db, touch.TouchId, Ct), x => Assert.Equal(stored, Property(x, "client_app_version")));
    }

    [Theory]
    [InlineData("12345678901234567890123456789012345678901234567890123456789012345")]
    [InlineData("()")]
    [InlineData(" ")]
    public async Task UnusableAppVersion_IsRejectedBeforeAnythingIsWritten(string version)
    {
        var link = await Link();
        Assert.Equal(400, await Rejected(() => Touch(link, context: Context() with { AppVersion = version })));
        await using var db = fixture.Context();
        Assert.False(await db.Set<AttributionTouch>().AnyAsync(x => x.LinkId == link.Id, Ct));
    }

    [Fact]
    public async Task ShareLinkAcceptsOnlyPlacesOfTheShareButton()
    {
        var actor = accounts.Add();
        string[] places = ["shop_detail", "coffee_detail", "roaster_detail", "profile", "check_in", "collection", "settings"];
        foreach (var place in places)
            Assert.Equal(place, (await InStore(x => x.CreateShareAsync(new(new("home"), place), Call(actor), Ct))).Data.SourceSnapshot.Placement);
        foreach (var place in new[] { "ad", "qr_counter", "story" })
            Assert.Equal(400, await Rejected(() => InStore(x => x.CreateShareAsync(new(new("home"), place), Call(actor), Ct))));
        await using var db = fixture.Context();
        Assert.Equal(places.Length, await db.Set<AcquisitionShare>().CountAsync(x => x.OwnerUserId == actor, Ct));
        var ad = await InStore(x => x.CreateLinkAsync(new("Ad", new("home"), "instagram", "paid_social", "ad"), Call(actor), Ct));
        Assert.Equal("ad", ad.Data.SourceSnapshot.Placement);
    }

    [Fact]
    public async Task KnownWebSourceWithoutAShortLink_SurvivesTheWayThroughGooglePlay()
    {
        var code = "utm_" + Guid.NewGuid().ToString("N");
        var campaign = (await InStore(x => x.CreateCampaignAsync(new(code, "UTM"), Call(Guid.NewGuid()), Ct))).Data;
        var web = (await InStore(x => x.TouchAsync(new(1, Guid.NewGuid(), new("external", LandingPath: "/", Utm: new("instagram", "paid_social", code, null)), Context()), Call(), Ct))).Data;
        var context = Context(platform: "android");
        var token = await Handoff("google_play", receipt: web.Receipt);
        var android = (await InStore(x => x.TouchAsync(new(1, Guid.NewGuid(), new("handoff", HandoffToken: token, Transport: "play_referrer"), context), Call(), Ct))).Data;
        Assert.Equal(("instagram", "paid_social", campaign.Id, "play_referrer"), (android.SourceSnapshot.Source, android.SourceSnapshot.Medium, android.SourceSnapshot.CampaignId, android.Method));

        var installed = await InStore(x => x.InstallationAsync(new(1, Guid.NewGuid(), "android", "google_play", true, context, android.Receipt, DateTimeOffset.UtcNow.AddMinutes(-1)),
            Call(token: android.ObserverToken), Ct));
        Assert.Equal("known", installed.Data.AttributionStatus);
        await using var db = fixture.Context();
        var events = await Events(db, android.TouchId, Ct);
        Assert.Equal(["acquisition_touch_observed", "installation_observed"], events.Select(x => x.Event).Order());
        Assert.All(events, x => Assert.Equal(campaign.Id.ToString(), Property(x, "campaign_id")));

        var bare = await Handoff("google_play");
        var unknown = await InStore(x => x.TouchAsync(new(1, Guid.NewGuid(), new("handoff", HandoffToken: bare, Transport: "play_referrer"), Context(platform: "android")), Call(), Ct));
        Assert.Equal("unknown", unknown.Data.SourceSnapshot.Source);
    }

    [Theory]
    [InlineData("apk", "android")]
    [InlineData("app_store", "android")]
    [InlineData("google_play", "ios")]
    [InlineData("google_play", "web")]
    public async Task PlayReferrer_NeedsAGooglePlayHandoffOnAndroid(string channel, string platform)
    {
        var link = await Link();
        var token = await Handoff(channel, link.Code);
        Task<AttributionResult<AttributionTouchDto>> Recover(string transport) => InStore(x =>
            x.TouchAsync(new(1, Guid.NewGuid(), new("handoff", HandoffToken: token, Transport: transport), Context(platform: platform)), Call(), Ct));
        Assert.Equal(400, await Rejected(() => Recover("play_referrer")));
        // Opening the link again proves the way itself, whatever the store was. The refused analytics did not spoil the handoff.
        Assert.Equal("reopened_link", (await Recover("reopened_link")).Data.Method);
    }

    [Fact]
    public async Task StoreInstallTime_IsRefusedForAnApk()
    {
        var context = Context(platform: "android");
        var token = await Handoff("google_play", (await Link()).Code);
        var touch = (await InStore(x => x.TouchAsync(new(1, Guid.NewGuid(), new("handoff", HandoffToken: token, Transport: "play_referrer"), context), Call(), Ct))).Data;
        Task<AttributionResult<AttributionInstallationDto>> Install(string channel) => InStore(x => x.InstallationAsync(
            new(1, Guid.NewGuid(), "android", channel, true, context, touch.Receipt, DateTimeOffset.UtcNow.AddMinutes(-1)), Call(token: touch.ObserverToken), Ct));
        Assert.Equal(400, await Rejected(() => Install("apk")));
        Assert.Equal(400, await Rejected(() => Install("unknown")));
        Assert.Equal(201, (await Install("google_play")).StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SameKeyWithANewObservation_IsAConflictForAnAccountAndAnObserver(bool signedIn)
    {
        var link = await Link();
        Guid? actor = signedIn ? accounts.Add() : null;
        var context = Context(actor);
        var observer = await Touch(await Link(), actor, context);
        var call = Call(actor, observer.ObserverToken);
        var request = new AttributionTouchRequest(1, Guid.NewGuid(), new("tracked_link", Code: link.Code), context);

        var same = await Task.WhenAll(InStore(x => x.TouchAsync(request, call, Ct)), InStore(x => x.TouchAsync(request, call, Ct)));
        Assert.Equal([200, 201], same.Select(x => x.StatusCode).Order());
        Assert.Equal(same[0].Data, same[1].Data);
        Assert.Equal(409, await Rejected(() => InStore(x => x.TouchAsync(request with { ObservationId = Guid.NewGuid() }, call, Ct))));
        await using var db = fixture.Context();
        Assert.Equal(1, await db.Set<AttributionTouch>().CountAsync(x => x.LinkId == link.Id, Ct));
        Assert.Equal(1, await db.Set<AttributionClick>().CountAsync(x => x.LinkId == link.Id, Ct));
    }

    [Fact]
    public async Task ParallelRequestsWithOneKeyAndDifferentObservations_WriteOnlyOne()
    {
        var link = await Link(); var actor = accounts.Add(); var call = Call(actor);
        async Task<int?> Send()
        {
            try { return (await InStore(x => x.TouchAsync(new(1, Guid.NewGuid(), new("tracked_link", Code: link.Code), Context(actor)), call, Ct))).StatusCode; }
            catch (AttributionException e) { return e.StatusCode; }
        }
        Assert.Equal<int?>([201, 409], (await Task.WhenAll(Send(), Send())).Order());
        await using var db = fixture.Context();
        Assert.Equal(1, await db.Set<AttributionClick>().CountAsync(x => x.LinkId == link.Id, Ct));
    }

    [Fact]
    public async Task RetrySavedUnderTheEarlierKeyScope_StillReturnsTheSameTouch()
    {
        var link = await Link(); var actor = accounts.Add(); var call = Call(actor);
        var request = new AttributionTouchRequest(1, Guid.NewGuid(), new("tracked_link", Code: link.Code), Context(actor));
        var first = await InStore(x => x.TouchAsync(request, call, Ct));
        await using var db = fixture.Context();
        var earlier = AttributionSecrets.Hash("touch:" + actor + ":" + request.ObservationId);
        Assert.Equal(1, await db.Set<AttributionIdempotencyRecord>().Where(x => x.RequestKey == call.IdempotencyKey)
            .ExecuteUpdateAsync(x => x.SetProperty(r => r.ScopeHash, earlier), Ct));
        var retry = await InStore(x => x.TouchAsync(request, call, Ct));
        Assert.Equal((200, first.Data), (retry.StatusCode, retry.Data));
    }
}
