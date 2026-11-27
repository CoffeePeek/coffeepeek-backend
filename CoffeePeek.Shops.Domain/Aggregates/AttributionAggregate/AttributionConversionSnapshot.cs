namespace CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;

/// <summary>Attribution-owned persisted data; never exposed as an HTTP request or response.</summary>
public sealed class AttributionConversionSnapshot
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UserId
    {
        get; set;
    }
    public string ConversionKind { get; set; } = "";
    public string BusinessFactKeyHash { get; set; } = "";
    public DateTimeOffset OccurredAtUtc
    {
        get; set;
    }
    public string SnapshotJson { get; set; } = "{}";
    public int ModelVersion { get; set; } = 1;
}
