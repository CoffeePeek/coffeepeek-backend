namespace CoffeePeek.MediaService.Services.CoffeeCutouts;

public interface ICoffeeBackgroundSegmenter
{
    Task<byte[]> MaskAsync(byte[] png, CancellationToken ct);
}
