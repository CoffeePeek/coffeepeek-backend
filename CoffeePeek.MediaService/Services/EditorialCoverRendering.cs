using CoffeePeek.Contract.Dtos.EditorialCollections;
using SkiaSharp;

namespace CoffeePeek.MediaService.Services;

internal static class EditorialCoverRendering
{
    public static bool IsValidCrop(EditorialCoverCrop? crop) => crop == null ||
        double.IsFinite(crop.X) && double.IsFinite(crop.Y) && double.IsFinite(crop.Width) && double.IsFinite(crop.Height)
        && crop.X >= 0 && crop.Y >= 0 && crop.Width > 0 && crop.Height > 0
        && crop.X + crop.Width <= 1.000001 && crop.Y + crop.Height <= 1.000001;

    public static byte[]? Render(byte[] source, EditorialCoverCrop? crop, int maximumWidth)
    {
        if (!IsValidCrop(crop)) return null;
        using var bitmap = SKBitmap.Decode(source);
        if (bitmap == null) return null;
        var rect = CropRectangle(bitmap.Width, bitmap.Height, crop);
        if (rect == null) return null;
        var width = Math.Max(3, Math.Min(maximumWidth, (int)rect.Value.Width) / 3 * 3);
        var height = width / 3 * 2;
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        surface.Canvas.Clear(SKColors.White);
        using var sourceImage = SKImage.FromBitmap(bitmap);
        surface.Canvas.DrawImage(sourceImage, rect.Value, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear));
        using var image = surface.Snapshot();
        using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, 85);
        return encoded?.ToArray();
    }

    private static SKRect? CropRectangle(int width, int height, EditorialCoverCrop? crop)
    {
        if (crop != null)
        {
            var w = (float)(crop.Width * width);
            var h = (float)(crop.Height * height);
            if (w < 3 || h < 2 || Math.Abs(w / h - 1.5) > 0.02) return null;
            return SKRect.Create((float)(crop.X * width), (float)(crop.Y * height), w, h);
        }
        var targetWidth = Math.Min(width, height * 1.5f);
        var targetHeight = targetWidth / 1.5f;
        return SKRect.Create((width - targetWidth) / 2, (height - targetHeight) / 2, targetWidth, targetHeight);
    }
}
