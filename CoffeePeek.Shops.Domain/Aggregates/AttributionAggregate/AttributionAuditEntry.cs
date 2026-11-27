namespace CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;

/// <summary>Attribution-owned persisted data; never exposed as an HTTP request or response.</summary>
public sealed class AttributionAuditEntry
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ActorId
    {
        get; set;
    }
    public Guid ResourceId
    {
        get; set;
    }
    public string Action { get; set; } = "";
    public DateTimeOffset CreatedAtUtc
    {
        get; set;
    }
}
