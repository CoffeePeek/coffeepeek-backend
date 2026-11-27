namespace CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;

/// <summary>Attribution-owned persisted data; never exposed as an HTTP request or response.</summary>
public sealed class AcquisitionLink
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Code { get; set; } = "";
    public string Kind { get; set; } = "marketing";
    public string Title { get; set; } = "";
    public string CanonicalPath { get; set; } = "/";
    public string DestinationJson { get; set; } = "{}";
    public string SourceJson { get; set; } = "{}";
    public string Source { get; set; } = "unknown";
    public Guid? CampaignId
    {
        get; set;
    }
    public Guid? PublisherAccountId
    {
        get; set;
    }
    public string State { get; set; } = "active";
    public bool TrackingEnabled { get; set; } = true;
    public DateTimeOffset CreatedAtUtc
    {
        get; set;
    }
    public DateTimeOffset? ExpiresAtUtc
    {
        get; set;
    }
    public long Revision { get; set; } = 1;
}
