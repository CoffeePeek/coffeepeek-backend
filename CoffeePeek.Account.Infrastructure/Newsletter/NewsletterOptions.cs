namespace CoffeePeek.Account.Infrastructure.Newsletter;

public sealed class NewsletterOptions
{
    public bool Enabled { get; set; }
    public string ApiKey { get; set; } = "";
    public string WebhookSecret { get; set; } = "";
    public Guid? SegmentId { get; set; }

    public bool IsConfigured => SegmentId.HasValue && SegmentId.Value != Guid.Empty && !string.IsNullOrWhiteSpace(ApiKey) &&
        WebhookSecret.StartsWith("whsec_", StringComparison.Ordinal) &&
        Convert.TryFromBase64String(WebhookSecret[6..], new byte[128], out var size) && size >= 16;
}
