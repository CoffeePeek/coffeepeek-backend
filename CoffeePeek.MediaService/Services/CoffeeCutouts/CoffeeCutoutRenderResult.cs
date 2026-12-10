namespace CoffeePeek.MediaService.Services.CoffeeCutouts;

public sealed record CoffeeCutoutRenderResult(byte[]? Bytes, int Width, int Height, double QualityScore, string? FallbackReason)
{
    public bool UsedSegmentation { get; init; }
    public static CoffeeCutoutRenderResult Fallback(string reason) => new(null, 0, 0, 0, reason);
}
