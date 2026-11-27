namespace CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;

/// <summary>Attribution-owned persisted data; never exposed as an HTTP request or response.</summary>
public sealed class AttributionObserver
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string TokenHash { get; set; } = "";
    public Guid? UserId
    {
        get; set;
    }
    public string SdkDistinctId { get; set; } = "";
    public string ContextJson { get; set; } = "{}";
    public string PermissionBasis { get; set; } = "";
    public string PermissionRevision { get; set; } = "";
    public DateTimeOffset CreatedAtUtc
    {
        get; set;
    }
    public DateTimeOffset AllowedUntilUtc
    {
        get; set;
    }
    public DateTimeOffset? RevokedAtUtc
    {
        get; set;
    }
}
