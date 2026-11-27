namespace CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;

/// <summary>Attribution-owned persisted data; never exposed as an HTTP request or response.</summary>
public sealed class AttributionTouch
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ObservationId
    {
        get; set;
    }
    public Guid ObserverId
    {
        get; set;
    }
    public Guid? UserId
    {
        get; set;
    }
    public Guid? LinkId
    {
        get; set;
    }
    public Guid? ShareId
    {
        get; set;
    }
    public Guid? ClickId
    {
        get; set;
    }
    public string SourceJson { get; set; } = "{}";
    public string Method { get; set; } = "no_signal";
    public string? ReceiptHash
    {
        get; set;
    }
    public DateTimeOffset ReceiptExpiresAtUtc
    {
        get; set;
    }
    public DateTimeOffset ObservedAtUtc
    {
        get; set;
    }
    public DateTimeOffset ReceivedAtUtc
    {
        get; set;
    }
    public DateTimeOffset? ClaimedAtUtc
    {
        get; set;
    }
}
