namespace CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;

/// <summary>Attribution-owned persisted data; never exposed as an HTTP request or response.</summary>
public sealed class AcquisitionShare
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid LinkId
    {
        get; set;
    }
    public Guid? OwnerUserId
    {
        get; set;
    }
    public DateTimeOffset CreatedAtUtc
    {
        get; set;
    }
}
