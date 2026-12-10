using SkiaSharp;
using CoffeePeek.Shared.Kernel.Media;

namespace CoffeePeek.MediaService.Services.CoffeeCutouts;

public sealed class CoffeeCutoutRenderer(ICoffeeBackgroundSegmenter segmenter)
{
    public async Task<CoffeeCutoutRenderResult> RenderAsync(byte[] bytes, CancellationToken ct)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0 ||
            (long)codec.Info.Width * codec.Info.Height > 16_000_000 || codec.FrameCount > 1)
            return CoffeeCutoutRenderResult.Fallback("invalid_source");
        using var decoded = SKBitmap.Decode(codec);
        if (decoded is null) return CoffeeCutoutRenderResult.Fallback("invalid_source");
        using var oriented = Orient(decoded, codec.EncodedOrigin);
        var scale = Math.Min(1d, 1200d / Math.Max(oriented.Width, oriented.Height));
        using var source = oriented.Resize(new SKImageInfo(Math.Max(1, (int)(oriented.Width * scale)),
            Math.Max(1, (int)(oriented.Height * scale)), SKColorType.Bgra8888, SKAlphaType.Unpremul),
            new SKSamplingOptions(SKFilterMode.Linear));
        if (source is null) return CoffeeCutoutRenderResult.Fallback("invalid_source");
        var pixels = source.Pixels;
        var transparent = pixels.Count(p => p.Alpha < 16);
        var fastPath = transparent >= pixels.Length * 0.01 && pixels.Count(p => p.Alpha >= 128) >= pixels.Length * 0.01;
        byte[] alpha;
        if (fastPath) alpha = pixels.Select(p => p.Alpha).ToArray();
        else
        {
            using var png = source.Encode(SKEncodedImageFormat.Png, 100);
            var maskBytes = await segmenter.MaskAsync(png.ToArray(), ct);
            using var maskData = SKData.CreateCopy(maskBytes);
            using var maskCodec = SKCodec.Create(maskData);
            if (maskCodec is null || maskCodec.Info.Width != source.Width || maskCodec.Info.Height != source.Height)
                return CoffeeCutoutRenderResult.Fallback("invalid_mask") with { UsedSegmentation = true };
            using var mask = SKBitmap.Decode(maskCodec);
            if (mask is null) return CoffeeCutoutRenderResult.Fallback("invalid_mask") with { UsedSegmentation = true };
            alpha = mask.Pixels.Select((p, i) => (byte)(p.Red * pixels[i].Alpha / 255)).ToArray();
        }
        ct.ThrowIfCancellationRequested();
        return Finish(source.Width, source.Height, pixels, alpha, fastPath, ct) with { UsedSegmentation = !fastPath };
    }

    private static CoffeeCutoutRenderResult Finish(int width, int height, SKColor[] pixels, byte[] alpha,
        bool fastPath, CancellationToken ct)
    {
        var count = alpha.Count(a => a >= 128);
        var coverage = count / (double)alpha.Length;
        if (count == 0 || !fastPath && (coverage < 0.12 || coverage > 0.92))
            return CoffeeCutoutRenderResult.Fallback("mask_area");
        var uncertain = alpha.Count(a => a is > 16 and < 239) / (double)alpha.Length;
        if (!fastPath && uncertain > 0.35) return CoffeeCutoutRenderResult.Fallback("uncertain_mask");
        var largest = LargestComponent(alpha, width, height, ct);
        if (largest / (double)count < 0.95) return CoffeeCutoutRenderResult.Fallback("fragmented_mask");
        var left = width; var top = height; var right = -1; var bottom = -1;
        var edges = new int[4];
        for (var y = 0; y < height; y++)
        {
            ct.ThrowIfCancellationRequested();
            for (var x = 0; x < width; x++)
            {
                if (alpha[y * width + x] < 128) continue;
                left = Math.Min(left, x); right = Math.Max(right, x);
                top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                if (x == 0) edges[0]++; if (x == width - 1) edges[1]++;
                if (y == 0) edges[2]++; if (y == height - 1) edges[3]++;
            }
        }
        if (!fastPath && edges[0] > height * 0.1 && edges[1] > height * 0.1 &&
            edges[2] > width * 0.1 && edges[3] > width * 0.1)
            return CoffeeCutoutRenderResult.Fallback("cropped_all_edges");
        // Transparent padding is created even when an already-transparent source is tightly cropped.
        const int padding = 6;
        var cropWidth = right - left + 1; var cropHeight = bottom - top + 1;
        using var crop = new SKBitmap(cropWidth + padding * 2, cropHeight + padding * 2, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        crop.Erase(SKColors.Transparent);
        for (var y = top; y <= bottom; y++)
            for (var x = left; x <= right; x++)
                crop.SetPixel(x - left + padding, y - top + padding, pixels[y * width + x].WithAlpha(alpha[y * width + x]));
        var scale = Math.Min(1d, CoffeeCutoutIdentity.MaxSide / (double)Math.Max(crop.Width, crop.Height));
        using var resized = crop.Resize(new SKImageInfo(Math.Max(1, (int)(crop.Width * scale)), Math.Max(1, (int)(crop.Height * scale)),
            SKColorType.Bgra8888, SKAlphaType.Unpremul), new SKSamplingOptions(SKFilterMode.Linear));
        if (resized is null) return CoffeeCutoutRenderResult.Fallback("encode_failed");
        using var encoded = resized.Encode(SKEncodedImageFormat.Webp, 90);
        if (encoded is null || encoded.Size > 2 * 1024 * 1024) return CoffeeCutoutRenderResult.Fallback("encode_failed");
        var result = encoded.ToArray();
        using var verified = SKBitmap.Decode(result);
        if (verified is null || !verified.Pixels.Any(p => p.Alpha < 16) || !verified.Pixels.Any(p => p.Alpha >= 128))
            return CoffeeCutoutRenderResult.Fallback("invalid_artifact");
        return new(result, resized.Width, resized.Height, (1 - uncertain) * largest / count, null);
    }

    private static int LargestComponent(byte[] alpha, int width, int height, CancellationToken ct)
    {
        var seen = new bool[alpha.Length]; var queue = new int[alpha.Length]; var largest = 0;
        for (var i = 0; i < alpha.Length; i++)
        {
            if (seen[i] || alpha[i] < 128) continue;
            ct.ThrowIfCancellationRequested();
            var head = 0; var tail = 1; queue[0] = i; seen[i] = true;
            while (head < tail)
            {
                var p = queue[head++]; var x = p % width; var y = p / width;
                if (x > 0) Visit(p - 1); if (x < width - 1) Visit(p + 1);
                if (y > 0) Visit(p - width); if (y < height - 1) Visit(p + width);
            }
            largest = Math.Max(largest, tail);
            void Visit(int p) { if (!seen[p] && alpha[p] >= 128) { seen[p] = true; queue[tail++] = p; } }
        }
        return largest;
    }

    private static SKBitmap Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var output = new SKBitmap(swap ? source.Height : source.Width, swap ? source.Width : source.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var canvas = new SKCanvas(output);
        canvas.Clear(SKColors.Transparent);
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: canvas.Translate(source.Width, 0); canvas.Scale(-1, 1); break;
            case SKEncodedOrigin.BottomRight: canvas.Translate(source.Width, source.Height); canvas.RotateDegrees(180); break;
            case SKEncodedOrigin.BottomLeft: canvas.Translate(0, source.Height); canvas.Scale(1, -1); break;
            case SKEncodedOrigin.LeftTop: canvas.RotateDegrees(90); canvas.Scale(1, -1); break;
            case SKEncodedOrigin.RightTop: canvas.Translate(source.Height, 0); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.RightBottom: canvas.Translate(source.Height, source.Width); canvas.RotateDegrees(90); canvas.Scale(-1, 1); break;
            case SKEncodedOrigin.LeftBottom: canvas.Translate(0, source.Width); canvas.RotateDegrees(270); break;
        }
        canvas.DrawBitmap(source, 0, 0);
        return output;
    }
}
