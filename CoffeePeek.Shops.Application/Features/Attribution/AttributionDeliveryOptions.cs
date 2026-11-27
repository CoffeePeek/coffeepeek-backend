namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Optional direct Capture v1 transport. Missing configuration never prevents application startup.</summary>
public sealed class AttributionDeliveryOptions
{
    public bool Enabled
    {
        get; set;
    }
    public string Host { get; set; } = "";
    public string ProjectToken { get; set; } = "";
    public int BatchSize { get; set; } = 50;
    public int PollSeconds { get; set; } = 5;
    public int RequestTimeoutSeconds { get; set; } = 10;
    public int LeaseSeconds { get; set; } = 180;
    public bool TryGetEndpoint(out Uri? endpoint)
    {
        endpoint = null;
        if (!Uri.TryCreate(Host, UriKind.Absolute, out var host) || host.Scheme != "https" ||
            host.UserInfo.Length != 0 || host.AbsolutePath != "/" || host.Query.Length != 0 || host.Fragment.Length != 0 ||
            string.IsNullOrWhiteSpace(ProjectToken) || ProjectToken.StartsWith("phx_", StringComparison.Ordinal) ||
            ProjectToken.Length > 64 || !ProjectToken.All(c => c is >= '!' and <= '~'))
            return false;
        endpoint = new Uri(host, "/i/v1/analytics/events");
        return true;
    }
}
