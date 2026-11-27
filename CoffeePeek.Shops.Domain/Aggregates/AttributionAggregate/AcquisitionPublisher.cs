namespace CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;

/// <summary>Attribution-owned persisted data; never exposed as an HTTP request or response.</summary>
public sealed class AcquisitionPublisher
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Source { get; set; } = "";
    public string Name { get; set; } = "";
    public string? ProfileUrl
    {
        get; set;
    }
    public string State { get; set; } = "active";
    public long Revision { get; set; } = 1;
    public DateTimeOffset CreatedAtUtc
    {
        get; set;
    }
}
