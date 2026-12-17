using CoffeePeek.MediaService.Services.CoffeeCutouts;
using Moq;
using SkiaSharp;

namespace CoffeePeek.MediaService.Tests;

public sealed class CoffeeCutoutRendererTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TransparentSource_TrimsWithoutCallingModel_AndKeepsAlpha()
    {
        var model = new Mock<ICoffeeBackgroundSegmenter>(MockBehavior.Strict);
        var result = await new CoffeeCutoutRenderer(model.Object).RenderAsync(Source(true), Ct);
        Assert.Null(result.FallbackReason); Assert.NotNull(result.Bytes);
        Assert.Equal(52, result.Width); Assert.Equal(112, result.Height);
        using var decoded = SKBitmap.Decode(result.Bytes);
        Assert.True(decoded.Pixels.Any(p => p.Alpha == 0));
        Assert.True(decoded.Pixels.Any(p => p.Alpha > 240));
        model.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task OpaqueSource_UsesMaskAndProducesTransparentWebp()
    {
        var model = Model(Mask());
        var result = await new CoffeeCutoutRenderer(model.Object).RenderAsync(Source(false), Ct);
        Assert.Null(result.FallbackReason); Assert.NotNull(result.Bytes);
        Assert.Equal(52, result.Width); Assert.Equal(112, result.Height);
        Assert.InRange(result.QualityScore, 0.95, 1);
        model.Verify(m => m.MaskAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("area")]
    [InlineData("fragmented")]
    [InlineData("uncertain")]
    [InlineData("edges")]
    [InlineData("wrong-size")]
    public async Task BadMasks_FallbackWithoutArtifact(string kind)
    {
        var model = Model(Mask(kind));
        var result = await new CoffeeCutoutRenderer(model.Object).RenderAsync(Source(false), Ct);
        Assert.NotNull(result.FallbackReason); Assert.Null(result.Bytes);
    }

    [Fact]
    public async Task ModelTimeout_IsNotMistakenForQualityFallback()
    {
        var model = new Mock<ICoffeeBackgroundSegmenter>();
        model.Setup(m => m.MaskAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());
        await Assert.ThrowsAsync<TimeoutException>(() => new CoffeeCutoutRenderer(model.Object).RenderAsync(Source(false), Ct));
    }

    [Fact]
    public async Task InvalidOriginal_FallbackWithoutCallingModel()
    {
        var model = new Mock<ICoffeeBackgroundSegmenter>(MockBehavior.Strict);
        var result = await new CoffeeCutoutRenderer(model.Object).RenderAsync("not an image"u8.ToArray(), Ct);
        Assert.Equal("invalid_source", result.FallbackReason); Assert.Null(result.Bytes);
    }

    [Fact]
    public async Task BodyLimit_IsEnforcedWhileStreaming()
    {
        await using var target = new CoffeeCutoutBuffer(4);
        await target.WriteAsync(new byte[4], Ct);
        await Assert.ThrowsAsync<InvalidDataException>(async () => await target.WriteAsync(new byte[1], Ct));
    }

    private static Mock<ICoffeeBackgroundSegmenter> Model(byte[] mask)
    {
        var model = new Mock<ICoffeeBackgroundSegmenter>();
        model.Setup(m => m.MaskAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>())).ReturnsAsync(mask);
        return model;
    }

    internal static byte[] Source(bool transparent)
    {
        using var bitmap = new SKBitmap(100, 140);
        bitmap.Erase(transparent ? SKColors.Transparent : SKColors.White);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Color = SKColors.SaddleBrown };
        canvas.DrawRect(30, 20, 40, 100, paint);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    private static byte[] Mask(string kind = "good")
    {
        using var bitmap = new SKBitmap(kind == "wrong-size" ? 99 : 100, 140);
        bitmap.Erase(kind == "uncertain" ? new SKColor(64, 64, 64) : SKColors.Black);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Color = kind == "uncertain" ? new SKColor(128, 128, 128) : SKColors.White };
        if (kind == "area") canvas.Clear(SKColors.White);
        else if (kind == "fragmented") { canvas.DrawRect(5, 20, 30, 100, paint); canvas.DrawRect(65, 20, 30, 100, paint); }
        else if (kind == "edges")
        {
            canvas.DrawRect(0, 0, 100, 140, paint);
            paint.Color = SKColors.Black; canvas.DrawRect(10, 10, 80, 120, paint);
        }
        else canvas.DrawRect(30, 20, 40, 100, paint);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
