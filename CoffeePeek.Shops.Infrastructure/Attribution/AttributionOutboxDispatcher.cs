using System.Text.Json.Nodes;
using CoffeePeek.Contract.Dtos.Attribution;
using CoffeePeek.Shops.Application.Features.Attribution;
using Microsoft.Extensions.Options;
namespace CoffeePeek.Shops.Infrastructure.Attribution;

/// <summary>Per-attempt consent check, last-mile privacy projection and at-least-once delivery.</summary>
public sealed class AttributionOutboxDispatcher(IAttributionOutboxStore store, IAttributionAccountLookup accounts, IAttributionCaptureClient capture,
    IOptions<AttributionDeliveryOptions> delivery, IOptions<AttributionOptions> collection, TimeProvider clock)
{
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        var settings = delivery.Value;
        if (!settings.Enabled || !settings.TryGetEndpoint(out _))
            return 0;
        var lease = await store.LeaseAsync(Math.Clamp(settings.BatchSize, 1, 50), TimeSpan.FromSeconds(Math.Clamp(settings.LeaseSeconds, 180, 600)), ct);
        if (lease is null)
            return 0;
        var items = await store.ReadAsync(lease, ct);
        var now = clock.GetUtcNow();
        var outcomes = new List<AttributionDeliveryOutcome>();
        var payloads = new Dictionary<Guid, JsonObject>();
        foreach (var item in items)
        {
            var state = item.CreatedAtUtc.AddDays(7) <= now ? "dead_letter" : !collection.Value.AnalyticsEnabled || !item.ObserverValid ? "cancelled" : null;
            if (state != null)
            {
                outcomes.Add(new(item.Id, state, state == "dead_letter" ? "retry_window_expired" : "observer_not_permitted"));
                continue;
            }
            if (item.PermissionBasis is not ("browser_opt_in" or "account_preference" or "guest_opt_in") || string.IsNullOrEmpty(item.PermissionRevision) || !AttributionCapturePayload.TryRead(item, out var payload))
            {
                outcomes.Add(new(item.Id, "dropped", "invalid_payload"));
                continue;
            }
            if (!item.UserId.HasValue && !item.ObserverUserId.HasValue && !collection.Value.GuestPlatforms.Contains(payload!["properties"]!["client_platform"]!.GetValue<string>()))
            {
                outcomes.Add(new(item.Id, "cancelled", "guest_not_permitted"));
                continue;
            }
            payloads[item.Id] = payload!;
        }
        var shares = payloads.Values.Select(x => x["properties"]?["share_id"]?.GetValue<string>()).Where(x => x != null).Select(x => Guid.Parse(x!)).Distinct().ToArray();
        var owners = await store.ShareOwnersAsync(shares, ct);
        var ids = items.Where(x => payloads.ContainsKey(x.Id)).SelectMany(x => new[] { x.UserId, x.ObserverUserId }).Concat(owners.Values).Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        using var gate = new SemaphoreSlim(4);
        var permissions = (await Task.WhenAll(ids.Select(async id =>
        {
            await gate.WaitAsync(ct);
            try
            {
                try
                {
                    return (Id: id, Account: await accounts.GetAsync(id, ct), Available: true);
                }
                catch (AttributionException ex) when (ex.StatusCode == 503) { return (Id: id, Account: (AttributionAccountDto?)null, Available: false); }
            }
            finally { gate.Release(); }
        }))).ToDictionary(x => x.Id);
        foreach (var item in items.Where(x => payloads.ContainsKey(x.Id)))
        {
            var actor = item.UserId ?? item.ObserverUserId;
            if (actor.HasValue)
            {
                var permission = permissions[actor.Value];
                if (!permission.Available)
                {
                    outcomes.Add(Retry(item, "permission_unavailable", null, null));
                    payloads.Remove(item.Id);
                    continue;
                }
                if (permission.Account?.AnalyticsEnabled != true)
                {
                    await store.CancelAccountAsync(actor.Value, ct);
                    outcomes.Add(new(item.Id, "cancelled", "account_not_permitted"));
                    payloads.Remove(item.Id);
                    continue;
                }
                if (permission.Account.PreferenceRevision != item.PermissionRevision)
                {
                    outcomes.Add(new(item.Id, "cancelled", "permission_changed"));
                    payloads.Remove(item.Id);
                    continue;
                }
            }
            var properties = (JsonObject)payloads[item.Id]["properties"]!;
            if (properties["share_id"] is { } share)
            {
                var owner = owners.GetValueOrDefault(Guid.Parse(share.GetValue<string>()));
                if (owner is null || !permissions.TryGetValue(owner.Value, out var permission) || !permission.Available || permission.Account?.AnalyticsEnabled != true)
                    properties.Remove("share_id");
            }
        }
        await store.CompleteAsync(lease, outcomes, ct);
        foreach (var outcome in outcomes)
            AttributionDeliveryTelemetry.Outcome(outcome.State, outcome.Code);
        if (payloads.Count == 0)
            return items.Length;
        var permit = await store.PrepareSendAsync(lease, payloads.Keys.ToArray(), ct);
        var send = payloads.Where(x => permit.EventIds.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value.ToJsonString());
        if (send.Count == 0)
            return items.Length;
        var result = await capture.SendAsync(lease.RequestId, permit.Attempt, send, ct);
        var indexed = items.ToDictionary(x => x.Id);
        var completed = result.Outcomes.Select(x => x.State == "pending" ? Retry(indexed[x.EventId], x.Code, x.HttpStatus, result.RetryAfterUtc) : x).ToArray();
        await store.CompleteAsync(lease, completed, ct);
        foreach (var outcome in completed)
            AttributionDeliveryTelemetry.Outcome(outcome.State, outcome.Code);
        return items.Length;
    }
    private AttributionDeliveryOutcome Retry(AttributionDeliveryItem item, string code, int? status, DateTimeOffset? retryAfter)
    {
        var now = clock.GetUtcNow();
        var deadline = item.CreatedAtUtc.AddDays(7);
        if (now >= deadline)
            return new(item.Id, "dead_letter", "retry_window_expired", status);
        var seconds = Math.Min(3600, 5 * Math.Pow(2, Math.Min(item.Attempts - 1, 12))) * (0.8 + Random.Shared.NextDouble() * 0.4);
        var next = now.AddSeconds(seconds);
        if (retryAfter > next)
            next = retryAfter.Value;
        if (next > deadline)
            next = deadline;
        return new(item.Id, "pending", code, status, next);
    }
}
