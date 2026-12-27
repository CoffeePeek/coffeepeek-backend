using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CoffeePeek.Contract.Dtos.Attribution;
using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;
using CoffeePeek.Shops.Persistance.AccountDeletion;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
namespace CoffeePeek.Shops.Persistance.Attribution;
/// <summary>Attribution-owned transactions. Advisory locks serialize only the affected capabilities/accounts.</summary>
public sealed partial class AttributionStore(ShopsDbContext db, IAttributionAccountLookup accounts,
    IAttributionDestinationResolver destinations, AttributionSecrets secrets, IOptions<AttributionOptions> options, TimeProvider clock) : IAttributionStore, IAttributionPrivacyStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private AttributionObserver? operationObserver;
    private string? checkedAccountRevision;
    private DateTimeOffset Now => clock.GetUtcNow();
    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);
    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Json) ?? throw new AttributionException("Stored attribution data is unavailable.", 503, "DEPENDENCY_UNAVAILABLE");
    private static Guid Actor(AttributionCall call) => call.UserId is { } actor && actor != Guid.Empty ? actor : throw new AttributionException("Authentication required.", 401, "UNAUTHORIZED");
    private async Task LockAsync(string key, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql())
            return;
        var value = BinaryPrimitives.ReadInt64BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes("coffeepeek-attribution:" + key)));
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({value})", ct);
    }
    /// <summary>The account lock comes before every other one, as in the account cleanup.</summary>
    private async Task LockActorAsync(Guid actor, CancellationToken ct)
    {
        await LockAsync("account:" + actor, ct);
        await RequireAccountAsync(actor, ct);
    }
    private async Task RequireAccountAsync(Guid user, CancellationToken ct)
    {
        if (await DeletedAccountGuard.IsDeletedAsync(db, user, ct))
            throw new AttributionException("Account was deleted.", 409, "ACCOUNT_DELETED");
    }
    private async Task<AttributionResult<T>> ExecuteAsync<T>(string scope, object request, AttributionCall call, Func<Task<T>> operation, CancellationToken ct, bool analytics = false, string? earlierScope = null, params string[] lockKeys)
    {
        AttributionRules.Require(call.IdempotencyKey != Guid.Empty, "Idempotency-Key is required.");
        var scopeHash = AttributionSecrets.Hash(scope);
        var earlierScopeHash = earlierScope is null ? scopeHash : AttributionSecrets.Hash(earlierScope);
        var requestHash = AttributionSecrets.Hash(Serialize(request));
        var observerId = string.IsNullOrEmpty(call.ObserverToken) ? (Guid?)null : await db.Set<AttributionObserver>().AsNoTracking()
            .Where(x => x.TokenHash == AttributionSecrets.Hash(call.ObserverToken)).Select(x => (Guid?)x.Id).SingleOrDefaultAsync(ct);
        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        var keys = lockKeys.Concat([$"idempotency:{scopeHash}:{call.IdempotencyKey}"]);
        if (call.UserId is { } account)
            keys = keys.Append("account:" + account);
        if (observerId.HasValue)
            keys = keys.Append($"observer:{observerId.Value}");
        foreach (var key in keys.Distinct().Order(StringComparer.Ordinal))
            await LockAsync(key, ct);
        if (call.UserId is { } user)
            await RequireAccountAsync(user, ct);
        try
        {
            var old = await db.Set<AttributionIdempotencyRecord>()
                .Where(x => (x.ScopeHash == scopeHash || x.ScopeHash == earlierScopeHash) && x.RequestKey == call.IdempotencyKey)
                .OrderByDescending(x => x.ScopeHash == scopeHash).FirstOrDefaultAsync(ct);
            if (old is not null)
            {
                if (old.RequestHash != requestHash)
                    throw new AttributionException("Idempotency key was used for another request.", 409, "IDEMPOTENCY_CONFLICT");
                if (old.ExpiresAtUtc <= Now)
                    throw new AttributionException("Request replay window expired; reconcile the original result.", 409, "IDEMPOTENCY_CONFLICT");
                if (analytics && old.ObserverId.HasValue)
                {
                    var previous = await db.Set<AttributionObserver>().AsNoTracking().SingleAsync(x => x.Id == old.ObserverId.Value, ct);
                    EnsureObserverState(previous, call.UserId, false);
                    if (previous.UserId.HasValue && previous.PermissionRevision != checkedAccountRevision)
                        throw new AttributionException("Observer authorization changed; start a new observation.", 401, "OBSERVER_EXPIRED");
                }
                var result = Read<T>(secrets.UnprotectReplay(old.ProtectedResponse));
                if (tx is not null)
                    await tx.CommitAsync(ct);
                return new(result, 200);
            }
            var data = await operation();
            db.Add(new AttributionIdempotencyRecord
            {
                ObserverId = analytics ? operationObserver?.Id : null,
                ScopeHash = scopeHash,
                RequestKey = call.IdempotencyKey,
                RequestHash = requestHash,
                ProtectedResponse = secrets.ProtectReplay(Serialize(data)),
                StatusCode = 201,
                CreatedAtUtc = Now,
                ExpiresAtUtc = Now.AddHours(24)
            });
            await db.SaveChangesAsync(ct);
            if (tx is not null)
                await tx.CommitAsync(ct);
            return new(data, 201);
        }
        catch (DbUpdateConcurrencyException) { throw new AttributionException("Resource revision changed.", 412, "REVISION_MISMATCH"); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new AttributionException("Attribution resource already exists; reconcile the request.", 409, "IDEMPOTENCY_CONFLICT");
        }
    }
    private async Task<AttributionAccountDto?> PermissionAsync(AttributionClientContext context, Guid? actor, CancellationToken ct)
    {
        AttributionRules.Context(context, actor);
        checkedAccountRevision = null;
        if (!options.Value.AnalyticsEnabled)
            throw new AttributionException("Analytics collection is disabled.", 403, "ANALYTICS_NOT_PERMITTED");
        if (actor.HasValue)
        {
            var account = await accounts.GetAsync(actor.Value, ct);
            if (account is null || !account.AnalyticsEnabled)
                throw new AttributionException("Account analytics are not permitted.", 403, "ANALYTICS_NOT_PERMITTED");
            checkedAccountRevision = account.PreferenceRevision;
            return account;
        }
        if (!options.Value.GuestPlatforms.Contains(context.Platform))
            throw new AttributionException("Guest analytics are not permitted.", 403, "ANALYTICS_NOT_PERMITTED");
        return null;
    }
    private void EnsureObserverState(AttributionObserver observer, Guid? actor, bool allowExpired)
    {
        if (observer.RevokedAtUtc.HasValue)
            throw new AttributionException("Observer was revoked.", 410, "OBSERVER_REVOKED");
        if (!allowExpired && (observer.AllowedUntilUtc <= Now || observer.CreatedAtUtc.AddDays(90) <= Now))
            throw new AttributionException("Observer lease expired.", 401, "OBSERVER_EXPIRED");
        if (observer.UserId.HasValue && observer.UserId != actor)
            throw new AttributionException("Observer does not belong to the authenticated account.", 409, "OBSERVER_ACCOUNT_MISMATCH");
    }
    private async Task<AttributionObserver> ObserverAsync(AttributionCall call, AttributionClientContext context, bool allowGuestTransition, CancellationToken ct, string? accountRevision = null)
    {
        if (string.IsNullOrWhiteSpace(call.ObserverToken))
            throw new AttributionException("Observer credential required.", 401, "OBSERVER_INVALID");
        AttributionRules.Text(call.ObserverToken, 4096);
        var hash = AttributionSecrets.Hash(call.ObserverToken);
        var observer = await db.Set<AttributionObserver>().SingleOrDefaultAsync(x => x.TokenHash == hash, ct)
            ?? throw new AttributionException("Invalid observer credential.", 401, "OBSERVER_INVALID");
        EnsureObserverState(observer, call.UserId, false);
        if (observer.UserId.HasValue && accountRevision != observer.PermissionRevision)
            throw new AttributionException("Observer authorization changed; start a new observation.", 401, "OBSERVER_EXPIRED");
        var original = Read<AttributionClientContext>(observer.ContextJson);
        if (original.Platform != context.Platform || original.Environment != context.Environment || (!allowGuestTransition && observer.SdkDistinctId != context.SdkDistinctId))
            throw new AttributionException("Observer context changed.", 409, "OBSERVER_ACCOUNT_MISMATCH");
        if (!allowGuestTransition && observer.UserId != call.UserId)
            throw new AttributionException("Claim the observer before changing identity.", 409, "OBSERVER_ACCOUNT_MISMATCH");
        observer.AllowedUntilUtc = new[] { Now.AddHours(options.Value.ObserverLeaseHours), observer.CreatedAtUtc.AddDays(90) }.Min();
        operationObserver = observer;
        return observer;
    }
    private async Task<AttributionTouch> ReceiptAsync(string receipt, Guid? actor, CancellationToken ct)
    {
        AttributionRules.Text(receipt, 4096);
        var hash = AttributionSecrets.Hash(receipt);
        var touch = await db.Set<AttributionTouch>().SingleOrDefaultAsync(x => x.ReceiptHash == hash, ct)
            ?? throw new AttributionException("Invalid attribution receipt.");
        if (touch.ReceiptExpiresAtUtc <= Now)
            throw new AttributionException("Attribution receipt expired.", 410, "ATTRIBUTION_RECEIPT_EXPIRED");
        var observer = await db.Set<AttributionObserver>().AsNoTracking().SingleAsync(x => x.Id == touch.ObserverId, ct);
        if (observer.RevokedAtUtc.HasValue)
            throw new AttributionException("Observer was revoked.", 410, "OBSERVER_REVOKED");
        if (observer.UserId.HasValue && observer.UserId != actor)
            throw new AttributionException("Receipt observer belongs to another account.", 409, "ATTRIBUTION_ALREADY_CLAIMED");
        if (touch.UserId.HasValue && touch.UserId != actor)
            throw new AttributionException("Attribution was already claimed.", 409, "ATTRIBUTION_ALREADY_CLAIMED");
        return touch;
    }
    private async Task<AcquisitionLink> CodeAsync(string code, bool tracking, CancellationToken ct)
    {
        AttributionRules.PublicCode(code);
        var link = await db.Set<AcquisitionLink>().SingleOrDefaultAsync(x => x.Code == code, ct)
            ?? throw new AttributionException("Link not found.", 404, "LINK_NOT_FOUND");
        if (link.State == "revoked" || link.ExpiresAtUtc <= Now)
            throw new AttributionException("Link is unavailable.", 410, "LINK_UNAVAILABLE");
        if (tracking && !link.TrackingEnabled)
            throw new AttributionException("Tracking is disabled for this link.", 403, "ANALYTICS_NOT_PERMITTED");
        return link;
    }
    private static void Revision(long actual, long expected)
    {
        if (actual != expected)
            throw new AttributionException("Resource revision changed.", 412, "REVISION_MISMATCH");
    }
    private static string? PatchText(JsonElement element, int max = 120)
    {
        if (element.ValueKind == JsonValueKind.Undefined)
            return null;
        AttributionRules.Require(element.ValueKind == JsonValueKind.String);
        return AttributionRules.Text(element.GetString(), max);
    }
    private void Audit(Guid actor, Guid resource, string action) => db.Add(new AttributionAuditEntry { ActorId = actor, ResourceId = resource, Action = action, CreatedAtUtc = Now });
    private static AttributionPublisherDto Map(AcquisitionPublisher x) => new(x.Id, x.Source, x.Name, x.ProfileUrl, x.State, x.Revision, x.CreatedAtUtc);
    private static AttributionCampaignDto Map(AcquisitionCampaign x) => new(x.Id, x.Code, x.Name, x.State, x.Revision, x.CreatedAtUtc);
    private Task<AttributionLinkDto> MapAsync(AcquisitionLink x, Guid? shareId, CancellationToken ct, Guid? owner = null)
    {
        var destination = Read<AttributionDestinationDto>(x.DestinationJson);
        return Task.FromResult(new AttributionLinkDto(x.Id, x.Code, options.Value.PublicBaseUrl.TrimEnd('/') + "/l/" + x.Code, x.Kind, x.Title, destination,
            x.CanonicalPath, Read<AttributionSourceDto>(x.SourceJson), shareId, x.State, x.TrackingEnabled, x.CreatedAtUtc, x.ExpiresAtUtc, x.Revision, owner));
    }
    private async Task<(AttributionSourceDto Source, string Method)> CurrentSourceAsync(Guid observer, CancellationToken ct)
    {
        var json = await db.Set<AttributionTouch>().AsNoTracking().Where(x => x.ObserverId == observer).OrderByDescending(x => x.ObservedAtUtc).ThenByDescending(x => x.Id).Select(x => new { x.SourceJson, x.Method }).FirstOrDefaultAsync(ct);
        return json is null ? (AttributionRules.Unknown, "unknown") : (Read<AttributionSourceDto>(json.SourceJson), json.Method);
    }
    private async Task EventAsync(string name, string key, AttributionObserver observer, AttributionClientContext context, AttributionSourceDto source, string method, Guid? actor, Dictionary<string, object?> extra, CancellationToken ct)
    {
        // Reports are read by people: the registered code goes next to the identifier.
        var campaignCode = source.CampaignId is { } campaign
            ? await db.Set<AcquisitionCampaign>().AsNoTracking().Where(x => x.Id == campaign).Select(x => x.Code).SingleOrDefaultAsync(ct)
            : null;
        var id = Guid.CreateVersion7();
        var now = Now;
        var properties = new Dictionary<string, object?>
        {
            ["event_id"] = id.ToString(),
            ["event_schema_version"] = 2,
            ["attribution_schema_version"] = 1,
            ["attribution_model_version"] = 1,
            ["event_origin"] = "server",
            ["app"] = "coffee-peek-backend",
            ["platform"] = "server",
            ["app_version"] = options.Value.ServerVersion,
            ["environment"] = context.Environment,
            ["auth_state"] = actor.HasValue ? "signed_in" : "guest",
            ["page_type"] = "server",
            ["client_platform"] = context.Platform,
            ["client_app"] = context.Platform == "web" ? "coffee-peek" : "coffee-peek-" + context.Platform,
            ["client_app_version"] = AttributionRules.AppVersion(context.AppVersion),
            ["attribution_status"] = source.Source == "unknown" ? "unknown" : "known",
            ["acquisition_source"] = source.Source,
            ["acquisition_medium"] = source.Medium,
            ["attribution_method"] = source.Source == "unknown" ? "unknown" : method,
            ["campaign_id"] = source.CampaignId?.ToString(),
            ["campaign_code"] = campaignCode,
            ["publisher_account_id"] = source.PublisherAccountId?.ToString(),
            ["placement"] = source.Placement
        };
        if (context.Device is { } device)
        {
            properties["client_os"] = device.Os;
            properties["client_os_version"] = device.OsVersion;
            properties["client_browser"] = device.Browser;
            properties["client_device_type"] = device.DeviceType;
        }
        foreach (var item in extra)
            properties[item.Key] = item.Value;
        var clean = properties.Where(x => x.Value is not null).ToDictionary(x => x.Key, x => x.Value);
        if (Encoding.UTF8.GetByteCount(Serialize(clean)) > 8192)
            throw new AttributionException("Analytics properties exceed the allowed size.");
        var payload = new Dictionary<string, object?>
        {
            ["event"] = name,
            ["uuid"] = id.ToString(),
            ["distinct_id"] = actor?.ToString() ?? observer.SdkDistinctId,
            ["timestamp"] = now,
            ["session_id"] = context.SessionId,
            ["options"] = new { process_person_profile = actor.HasValue },
            ["properties"] = clean
        };
        db.Add(new AttributionOutboxEvent { Id = id, DeduplicationKey = key, ObserverId = observer.Id, UserId = actor, Event = name, PayloadJson = Serialize(payload), OccurredAtUtc = now, CreatedAtUtc = now, PermissionBasis = context.PermissionBasis, PermissionRevision = observer.PermissionRevision });
    }
}
