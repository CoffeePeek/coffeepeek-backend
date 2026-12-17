namespace CoffeePeek.MediaService.Configuration;

public sealed class CoffeeCutoutOptions
{
    public bool Enabled { get; set; }
    public string SegmenterEndpoint { get; set; } = "http://coffee-cutout:8080";
    public string SegmenterToken { get; set; } = "";
    public int Concurrency { get; set; } = 1;
    public int MaxAttempts { get; set; } = 3;
    public int AttemptTimeoutSeconds { get; set; } = 60;
    public bool IsValid() => Concurrency is >= 1 and <= 4 && MaxAttempts is >= 1 and <= 10 &&
        AttemptTimeoutSeconds is >= 10 and <= 120 && (!Enabled || SegmenterToken.Length >= 32 &&
        Uri.TryCreate(SegmenterEndpoint, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && string.IsNullOrEmpty(uri.UserInfo));
}
