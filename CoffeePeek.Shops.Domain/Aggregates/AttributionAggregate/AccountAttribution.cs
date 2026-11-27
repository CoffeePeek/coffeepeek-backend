namespace CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;

/// <summary>Attribution-owned persisted data; never exposed as an HTTP request or response.</summary>
public sealed class AccountAttribution
{
    public Guid UserId
    {
        get; set;
    }
    public Guid? FirstKnownTouchId
    {
        get; set;
    }
    public Guid? LastNonDirectTouchId
    {
        get; set;
    }
    public string? FirstKnownSnapshotJson
    {
        get; set;
    }
    public long Revision { get; set; } = 1;
    public DateTimeOffset UpdatedAtUtc
    {
        get; set;
    }
}
