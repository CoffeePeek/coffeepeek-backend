namespace CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;

/// <summary>Attribution-owned persisted data; never exposed as an HTTP request or response.</summary>
public sealed class AttributionIdempotencyRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid? ObserverId
    {
        get; set;
    }
    public string ScopeHash { get; set; } = "";
    public Guid RequestKey
    {
        get; set;
    }
    public string RequestHash { get; set; } = "";
    public string ProtectedResponse { get; set; } = "";
    public int StatusCode
    {
        get; set;
    }
    public DateTimeOffset CreatedAtUtc
    {
        get; set;
    }
    public DateTimeOffset ExpiresAtUtc
    {
        get; set;
    }
}
