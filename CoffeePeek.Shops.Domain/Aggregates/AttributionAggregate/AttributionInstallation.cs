namespace CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;

/// <summary>Attribution-owned persisted data; never exposed as an HTTP request or response.</summary>
public sealed class AttributionInstallation
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid InstallationId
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
    public Guid? TouchId
    {
        get; set;
    }
    public string Platform { get; set; } = "";
    public string InstallChannel { get; set; } = "unknown";
    public bool FirstRunObserved
    {
        get; set;
    }
    public DateTimeOffset ObservedAtUtc
    {
        get; set;
    }
    public DateTimeOffset? ReportedStoreInstallStartedAtUtc
    {
        get; set;
    }
}
