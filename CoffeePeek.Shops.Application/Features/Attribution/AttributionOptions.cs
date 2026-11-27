namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Attribution is opt-in at deployment; functional links remain available.</summary>
public sealed class AttributionOptions
{
    public bool AnalyticsEnabled
    {
        get; set;
    }
    public string PublicBaseUrl { get; set; } = "https://coffeepeek.by";
    public string[] GuestPlatforms { get; set; } = ["web"];
    public int ObserverLeaseHours { get; set; } = 24;
    public int EvidenceDays { get; set; } = 30;
    public string ServerVersion { get; set; } = "unknown";
}
