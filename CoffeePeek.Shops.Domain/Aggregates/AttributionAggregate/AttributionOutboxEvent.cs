namespace CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;

/// <summary>Attribution-owned persisted data; never exposed as an HTTP request or response.</summary>
public sealed class AttributionOutboxEvent
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string DeduplicationKey { get; set; } = "";
    public Guid? ObserverId
    {
        get; set;
    }
    public Guid? UserId
    {
        get; set;
    }
    public string Event { get; set; } = "";
    public string PayloadJson { get; set; } = "{}";
    public Guid? RequestId
    {
        get; set;
    }
    public Guid? LeaseToken
    {
        get; set;
    }
    public int TransportAttempts
    {
        get; set;
    }
    public string PermissionBasis { get; set; } = "";
    public string PermissionRevision { get; set; } = "";
    public string? LastOutcomeCode
    {
        get; set;
    }
    public int? LastHttpStatus
    {
        get; set;
    }
    public string State { get; set; } = "pending";
    public DateTimeOffset OccurredAtUtc
    {
        get; set;
    }
    public DateTimeOffset CreatedAtUtc
    {
        get; set;
    }
    public int Attempts
    {
        get; set;
    }
    public DateTimeOffset? NextAttemptAtUtc
    {
        get; set;
    }
    public DateTimeOffset? LeaseUntilUtc
    {
        get; set;
    }
    public DateTimeOffset? CompletedAtUtc
    {
        get; set;
    }
}
