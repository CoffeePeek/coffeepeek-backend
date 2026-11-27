namespace CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;

/// <summary>Attribution-owned persisted data; never exposed as an HTTP request or response.</summary>
public sealed class AttributionClick
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid LinkId
    {
        get; set;
    }
    public Guid ObserverId
    {
        get; set;
    }
    public DateTimeOffset ObservedAtUtc
    {
        get; set;
    }
}
