using CoffeePeek.Contract.Dtos.Attribution;
using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Shops.Persistance.Attribution;

public sealed partial class AttributionStore
{
    public async Task<AttributionResult<AttributionTouchDto>> TouchAsync(AttributionTouchRequest request, AttributionCall call, CancellationToken ct)
    {
        AttributionRules.Version(request.ContractVersion);
        AttributionRules.Require(request.ObservationId != Guid.Empty);
        AttributionRules.Entry(request.Entry);
        var account = await PermissionAsync(request.Context, call.UserId, ct);
        AttributionHandoff? handoff = request.Entry.Kind == "handoff" ? Handoff(request.Entry.HandoffToken!) : null;
        // Only Google Play hands the referrer over, and only to Android: a handoff for another store proves nothing about it.
        if (request.Entry.Transport == "play_referrer")
            AttributionRules.Require(handoff!.Channel == "google_play" && request.Context.Platform == "android", "Handoff does not belong to Google Play.");
        Guid? originObserver = null;
        if (handoff?.TouchId is { } originTouch)
            originObserver = await db.Set<AttributionTouch>().AsNoTracking().Where(x => x.Id == originTouch).Select(x => (Guid?)x.ObserverId).SingleOrDefaultAsync(ct);
        var keys = new List<string>();
        if (originObserver.HasValue)
            keys.Add("observer:" + originObserver.Value);
        if (call.UserId.HasValue)
            keys.Add("account:" + call.UserId.Value);
        // Only a guest's first observation has neither an account nor an observer yet, so its own id bounds the key.
        // The same rule used to apply to everyone: those records still answer retries.
        var firstScope = "touch:" + (call.UserId?.ToString() ?? "guest") + ":" + request.ObservationId;
        var scope = call.UserId.HasValue ? "touch:" + call.UserId.Value
            : string.IsNullOrEmpty(call.ObserverToken) ? firstScope : "touch:observer:" + AttributionSecrets.Hash(call.ObserverToken);
        return await ExecuteAsync(scope, request, call, async () =>
        {
            AttributionObserver observer;
            string token;
            if (string.IsNullOrEmpty(call.ObserverToken))
            {
                token = AttributionSecrets.Token();
                observer = new()
                {
                    TokenHash = AttributionSecrets.Hash(token),
                    UserId = call.UserId,
                    SdkDistinctId = request.Context.SdkDistinctId,
                    ContextJson = Serialize(request.Context),
                    PermissionBasis = request.Context.PermissionBasis,
                    PermissionRevision = account?.PreferenceRevision ?? request.Context.PermissionPolicyVersion,
                    CreatedAtUtc = Now,
                    AllowedUntilUtc = Now.AddHours(options.Value.ObserverLeaseHours)
                };
                db.Add(observer);
                operationObserver = observer;
            }
            else
            {
                observer = await ObserverAsync(call, request.Context, false, ct, account?.PreferenceRevision);
                token = call.ObserverToken;
            }
            AcquisitionLink? link = null;
            AttributionTouch? original = null;
            AttributionSourceDto source;
            string method;
            if (request.Entry.Kind == "external")
            {
                source = AttributionRules.External(request.Entry);
                method = source.Source == "unknown" ? "no_signal" : request.Entry.Utm is { Source: not null, Medium: not null } utm && utm.Source == source.Source && utm.Medium == source.Medium ? "utm" : "referrer";
                if (request.Entry.Utm?.Campaign is { } campaign && source.Source != "unknown")
                {
                    var id = await db.Set<AcquisitionCampaign>().AsNoTracking().Where(x => x.Code == campaign && x.State == "active").Select(x => (Guid?)x.Id).SingleOrDefaultAsync(ct);
                    source = source with
                    {
                        CampaignId = id
                    };
                }
            }
            else
            {
                var code = handoff?.Code ?? request.Entry.Code;
                if (code is not null)
                    link = await CodeAsync(code, true, ct);
                source = link is null ? AttributionRules.Unknown : Read<AttributionSourceDto>(link.SourceJson);
                method = request.Entry.Kind == "handoff" ? request.Entry.Transport! : request.Entry.Kind == "explicit_code" ? "explicit_code" : "tracked_link";
                if (link is not null)
                    await destinations.ResolveAsync(Read<AttributionDestinationDto>(link.DestinationJson), ct);
                if (handoff?.TouchId is { } originalId)
                {
                    original = await db.Set<AttributionTouch>().SingleOrDefaultAsync(x => x.Id == originalId, ct) ?? throw new AttributionException("Handoff evidence is no longer available.", 410, "HANDOFF_EXPIRED");
                    var originalObserver = await db.Set<AttributionObserver>().AsNoTracking().SingleAsync(x => x.Id == original.ObserverId, ct);
                    if (originalObserver.RevokedAtUtc.HasValue)
                        throw new AttributionException("Observer was revoked.", 410, "OBSERVER_REVOKED");
                    if ((originalObserver.UserId.HasValue && originalObserver.UserId != call.UserId) || (original.UserId.HasValue && original.UserId != call.UserId))
                        throw new AttributionException("Handoff belongs to another account.", 409, "ATTRIBUTION_ALREADY_CLAIMED");
                    if (original.LinkId != link?.Id)
                        throw new AttributionException("Handoff link does not match its evidence.");
                    // Without a link the source lives only in the original observation.
                    if (link is null)
                        source = Read<AttributionSourceDto>(original.SourceJson);
                }
            }
            var now = Now;
            Guid? clickId = original?.ClickId;
            if (request.Entry.Kind == "tracked_link" && link is not null)
            {
                var click = new AttributionClick { LinkId = link.Id, ObserverId = observer.Id, ObservedAtUtc = now };
                db.Add(click);
                clickId = click.Id;
            }
            var share = link is null ? null : await db.Set<AcquisitionShare>().AsNoTracking().SingleOrDefaultAsync(x => x.LinkId == link.Id, ct);
            var receipt = AttributionSecrets.Token();
            var touch = new AttributionTouch
            {
                ObservationId = request.ObservationId,
                ObserverId = observer.Id,
                UserId = call.UserId,
                LinkId = link?.Id,
                ShareId = share?.Id,
                ClickId = clickId,
                SourceJson = Serialize(source),
                Method = method,
                ReceiptHash = AttributionSecrets.Hash(receipt),
                ReceiptExpiresAtUtc = now.AddDays(options.Value.EvidenceDays),
                ObservedAtUtc = now,
                ReceivedAtUtc = now
            };
            db.Add(touch);
            var extra = new Dictionary<string, object?> { ["touch_id"] = touch.Id.ToString(), ["link_id"] = link?.Id.ToString(), ["click_id"] = clickId?.ToString() };
            if (share?.OwnerUserId is { } owner)
            {
                try
                {
                    if ((await accounts.GetAsync(owner, ct))?.AnalyticsEnabled == true)
                        extra["share_id"] = share.Id.ToString();
                }
                catch (AttributionException) {/* Owner identity/export remains unavailable. */}
            }
            await EventAsync("acquisition_touch_observed", "touch:" + touch.Id, observer, request.Context, source, method, call.UserId, extra, ct);
            if (request.Entry.Kind == "tracked_link" && clickId.HasValue)
                await EventAsync("link_opened", "click:" + clickId, observer, request.Context, source, method, call.UserId, extra, ct);
            // A signed-in touch is not automatically an acquisition claim; self-referral is checked by ClaimAsync.
            return new AttributionTouchDto(touch.Id, clickId, link?.Id, share?.Id, now, source, method, receipt, touch.ReceiptExpiresAtUtc, token, observer.AllowedUntilUtc);
        }, ct, true, firstScope, keys.ToArray());
    }
    public async Task<AttributionResult<AttributionClaimDto>> ClaimAsync(AttributionClaimRequest request, AttributionCall call, CancellationToken ct)
    {
        AttributionRules.Version(request.ContractVersion);
        var actor = Actor(call);
        var account = await PermissionAsync(request.Context, actor, ct);
        AttributionRules.Text(request.Receipt, 4096);
        var hash = AttributionSecrets.Hash(request.Receipt);
        var origin = await db.Set<AttributionTouch>().AsNoTracking().Where(x => x.ReceiptHash == hash).Select(x => new { x.ObserverId }).SingleOrDefaultAsync(ct);
        var keys = new[] { "account:" + actor, "receipt:" + hash, "observer:" + origin?.ObserverId };
        var result = await ExecuteAsync("claim:" + actor, request, call, async () =>
        {
            var observer = await ObserverAsync(call, request.Context, true, ct, account?.PreferenceRevision);
            var touch = await ReceiptAsync(request.Receipt, actor, ct);
            var association = touch.ObservedAtUtc <= account!.CreatedAtUtc ? "pre_registration" :
                touch.Method is "play_referrer" or "reopened_link" or "explicit_code" && Now <= account.CreatedAtUtc.AddHours(24) ? "recovered_after_signup" : "existing_account";
            var state = await db.Set<AccountAttribution>().SingleOrDefaultAsync(x => x.UserId == actor, ct);
            if (touch.ClaimedAtUtc.HasValue)
                return new AttributionClaimDto("already_attached", touch.Id, association, state?.Revision ?? 0);
            if (touch.ShareId.HasValue && await db.Set<AcquisitionShare>().AnyAsync(x => x.Id == touch.ShareId && x.OwnerUserId == actor, ct))
                return new AttributionClaimDto("ignored_self_referral", touch.Id, association, state?.Revision ?? 0);
            if (observer.UserId is null)
            {
                observer.UserId = actor;
                observer.SdkDistinctId = actor.ToString();
                observer.ContextJson = Serialize(request.Context);
                observer.PermissionRevision = account.PreferenceRevision;
            }
            touch.UserId = actor;
            touch.ClaimedAtUtc = Now;
            var source = Read<AttributionSourceDto>(touch.SourceJson);
            if (state is null)
            {
                state = new AccountAttribution { UserId = actor, UpdatedAtUtc = Now };
                db.Add(state);
            }
            else
                state.Revision++;
            if (source.Source != "unknown")
            {
                if (state.FirstKnownTouchId is null && state.FirstKnownSnapshotJson is null)
                {
                    state.FirstKnownTouchId = touch.Id;
                    state.FirstKnownSnapshotJson = Serialize(new AttributionFirstSourceSnapshot(source, touch.ObservedAtUtc, touch.Method));
                }
                var previous = state.LastNonDirectTouchId.HasValue ? await db.Set<AttributionTouch>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == state.LastNonDirectTouchId, ct) : null;
                if (previous is null || touch.ObservedAtUtc > previous.ObservedAtUtc || (touch.ObservedAtUtc == previous.ObservedAtUtc && touch.Id.CompareTo(previous.Id) > 0))
                    state.LastNonDirectTouchId = touch.Id;
            }
            state.UpdatedAtUtc = Now;
            await EventAsync("attribution_attached", "claim:" + actor + ":" + touch.Id, observer, request.Context, source, touch.Method, actor, new()
            {
                ["touch_id"] = touch.Id.ToString(),
                ["link_id"] = touch.LinkId?.ToString(),
                ["click_id"] = touch.ClickId?.ToString(),
                ["association"] = association
            }, ct);
            return new AttributionClaimDto("attached", touch.Id, association, state.Revision);
        }, ct, true, null, keys);
        return result with
        {
            StatusCode = 200
        };
    }
    public async Task<AttributionResult<AttributionInstallationDto>> InstallationAsync(AttributionInstallationRequest request, AttributionCall call, CancellationToken ct)
    {
        AttributionRules.Version(request.ContractVersion);
        var account = await PermissionAsync(request.Context, call.UserId, ct);
        AttributionRules.Require(request.InstallationId != Guid.Empty && request.Platform == request.Context.Platform && request.Platform is "android" or "ios");
        AttributionRules.Require(request.InstallChannel is "google_play" or "app_store" or "apk" or "unknown");
        AttributionRules.Require(request.Platform == "android" ? request.InstallChannel != "app_store" : request.InstallChannel is "app_store" or "unknown");
        var origin = request.Receipt is null ? null : await db.Set<AttributionTouch>().AsNoTracking().Where(x => x.ReceiptHash == AttributionSecrets.Hash(request.Receipt)).Select(x => new { x.ObserverId }).SingleOrDefaultAsync(ct);
        var existed = false;
        var result = await ExecuteAsync("installation:" + (call.UserId?.ToString() ?? "guest"), request, call, async () =>
        {
            var observer = await ObserverAsync(call, request.Context, false, ct, account?.PreferenceRevision);
            var touch = request.Receipt is null ? null : await ReceiptAsync(request.Receipt, call.UserId, ct);
            if (request.ReportedStoreInstallStartedAtUtc.HasValue)
                AttributionRules.Require(touch?.Method == "play_referrer" && request.Platform == "android" && request.InstallChannel == "google_play" && request.ReportedStoreInstallStartedAtUtc <= Now);
            var old = await db.Set<AttributionInstallation>().SingleOrDefaultAsync(x => x.InstallationId == request.InstallationId, ct);
            if (old is not null)
            {
                existed = true;
                return new AttributionInstallationDto(old.Id, old.ObservedAtUtc, old.FirstRunObserved, old.ObserverId == observer.Id && old.UserId == call.UserId && touch is not null && old.TouchId == touch.Id && Read<AttributionSourceDto>(touch.SourceJson).Source != "unknown" ? "known" : "unknown");
            }
            var source = touch is null ? AttributionRules.Unknown : Read<AttributionSourceDto>(touch.SourceJson);
            var row = new AttributionInstallation
            {
                InstallationId = request.InstallationId,
                ObserverId = observer.Id,
                UserId = call.UserId,
                TouchId = touch?.Id,
                Platform = request.Platform,
                InstallChannel = request.InstallChannel,
                FirstRunObserved = request.FirstRunObserved,
                ObservedAtUtc = Now,
                ReportedStoreInstallStartedAtUtc = request.ReportedStoreInstallStartedAtUtc?.ToUniversalTime()
            };
            db.Add(row);
            await EventAsync("installation_observed", "installation:" + row.Id, observer, request.Context, source, touch?.Method ?? "unknown", call.UserId,
                new()
                {
                    ["installation_id"] = request.InstallationId.ToString(),
                    ["install_channel"] = request.InstallChannel,
                    ["first_run_observed"] = request.FirstRunObserved,
                    ["touch_id"] = touch?.Id.ToString(),
                    ["link_id"] = touch?.LinkId?.ToString(),
                    ["click_id"] = touch?.ClickId?.ToString()
                }, ct);
            return new AttributionInstallationDto(row.Id, row.ObservedAtUtc, row.FirstRunObserved, source.Source == "unknown" ? "unknown" : "known");
        }, ct, true, null, "installation:" + request.InstallationId, "observer:" + origin?.ObserverId);
        return existed ? result with
        {
            StatusCode = 200
        } : result;
    }
    public async Task RevokeObserverAsync(string token, CancellationToken ct)
    {
        AttributionRules.Text(token, 4096);
        var hash = AttributionSecrets.Hash(token);
        var id = await db.Set<AttributionObserver>().AsNoTracking().Where(x => x.TokenHash == hash).Select(x => (Guid?)x.Id).SingleOrDefaultAsync(ct)
            ?? throw new AttributionException("Invalid observer credential.", 401, "OBSERVER_INVALID");
        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        await LockAsync("observer:" + id, ct);
        var observer = await db.Set<AttributionObserver>().SingleAsync(x => x.Id == id, ct);
        observer.RevokedAtUtc ??= Now;
        if (db.Database.IsRelational())
            await db.Set<AttributionOutboxEvent>().Where(x => x.ObserverId == id && x.State == "pending").ExecuteUpdateAsync(p => p.SetProperty(x => x.State, "cancelled").SetProperty(x => x.CompletedAtUtc, (DateTimeOffset?)Now).SetProperty(x => x.PayloadJson, "{}").SetProperty(x => x.LeaseToken, (Guid?)null).SetProperty(x => x.LeaseUntilUtc, (DateTimeOffset?)null).SetProperty(x => x.NextAttemptAtUtc, (DateTimeOffset?)null).SetProperty(x => x.LastOutcomeCode, "observer_revoked"), ct);
        else
            foreach (var item in await db.Set<AttributionOutboxEvent>().Where(x => x.ObserverId == id && x.State == "pending").ToArrayAsync(ct))
            {
                item.State = "cancelled";
                item.PayloadJson = "{}";
                item.LeaseToken = null;
                item.LeaseUntilUtc = null;
                item.NextAttemptAtUtc = null;
                item.LastOutcomeCode = "observer_revoked";
                item.CompletedAtUtc = Now;
            }
        await db.SaveChangesAsync(ct);
        if (tx is not null)
            await tx.CommitAsync(ct);
    }
}
