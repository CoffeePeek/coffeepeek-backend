using System.Diagnostics.Metrics;
using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.Shops.Application.Observability;
namespace CoffeePeek.Shops.Infrastructure.Attribution;
/// <summary>Only bounded outcome dimensions; no account/event IDs, payloads, tokens or exception messages.</summary>
public static class AttributionDeliveryTelemetry
{
    private static readonly Meter Meter = new(ShopsTelemetry.InstrumentationName);
    private static readonly Counter<long> Outcomes = Meter.CreateCounter<long>("shops.attribution.delivery.outcomes", description: "Observed delivery decisions and cloud results, including fenced late results.");
    private static readonly Counter<long> Failures = Meter.CreateCounter<long>("shops.attribution.worker.failures");
    private static readonly Counter<long> Purged = Meter.CreateCounter<long>("shops.attribution.retention.rows");
    private static Snapshot? snapshot;
    static AttributionDeliveryTelemetry()
    {
        Meter.CreateObservableGauge("shops.attribution.outbox.pending", () => Read(s => s.Status.Pending));
        Meter.CreateObservableGauge("shops.attribution.outbox.dead_letters", () => Read(s => s.Status.DeadLetters));
        Meter.CreateObservableGauge("shops.attribution.outbox.oldest_pending_age", () => Read(s => s.Status.OldestPendingAtUtc is { } oldest ? Math.Max(0, (DateTimeOffset.UtcNow - oldest).TotalSeconds) : 0), unit: "s");
        Meter.CreateObservableGauge("shops.attribution.outbox.sample_age", () => Read(s => Math.Max(0, (DateTimeOffset.UtcNow - s.SampledAt).TotalSeconds)), unit: "s");
        Meter.CreateObservableGauge("shops.attribution.delivery.configured", () => Read(s => s.Configured ? 1 : 0));
    }
    private static IEnumerable<Measurement<double>> Read(Func<Snapshot, double> value)
    {
        var current = Volatile.Read(ref snapshot);
        return current == null ? [] : [new(value(current))];
    }
    public static void Sample(AttributionOutboxStatus status, DateTimeOffset sampledAt, bool configured) => Volatile.Write(ref snapshot, new(status, sampledAt, configured));
    public static void Outcome(string state, string code) => Outcomes.Add(1, new KeyValuePair<string, object?>("state", state), new KeyValuePair<string, object?>("code", code));
    public static void WorkerFailure(string worker) => Failures.Add(1, new KeyValuePair<string, object?>("worker", worker));
    public static void Retention(int count) => Purged.Add(count);
    private sealed record Snapshot(AttributionOutboxStatus Status, DateTimeOffset SampledAt, bool Configured);
}
