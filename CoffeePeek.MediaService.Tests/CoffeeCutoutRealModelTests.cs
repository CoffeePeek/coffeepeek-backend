using System.Text.Json;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Services.CoffeeCutouts;
using Microsoft.Extensions.Options;

namespace CoffeePeek.MediaService.Tests;

[Trait("Category", "LiveCoffeeCutout")]
public sealed class CoffeeCutoutRealModelTests
{
    [Fact]
    public async Task RealModel_PublicPackSample_ProducesInspectableArtifactsAndQualityReport()
    {
        var endpoint = Environment.GetEnvironmentVariable("COFFEEPEEK_CUTOUT_ENDPOINT");
        var token = Environment.GetEnvironmentVariable("COFFEEPEEK_CUTOUT_TOKEN");
        var folder = Environment.GetEnvironmentVariable("COFFEEPEEK_CUTOUT_SAMPLE_DIR");
        Assert.SkipUnless(endpoint != null && token != null && folder != null,
            "Set local segmentation endpoint/token and sample directory for the explicit real-model gate.");
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
        var renderer = new CoffeeCutoutRenderer(new CoffeeBackgroundSegmenter(http, Options.Create(new CoffeeCutoutOptions
            { SegmenterEndpoint = endpoint!, SegmenterToken = token! })));
        var output = Path.Combine(folder!, "results"); Directory.CreateDirectory(output);
        var reports = new List<object>(); var ready = 0;
        foreach (var file in Directory.GetFiles(folder!).Where(f => Path.GetExtension(f) is ".png" or ".jpg" or ".webp"))
        {
            var result = await renderer.RenderAsync(await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
            if (result.Bytes is not null)
            {
                ready++;
                await File.WriteAllBytesAsync(Path.Combine(output, Path.GetFileNameWithoutExtension(file) + ".webp"), result.Bytes, TestContext.Current.CancellationToken);
            }
            reports.Add(new { Source = Path.GetFileName(file), Ready = result.Bytes != null, result.UsedSegmentation, result.Width, result.Height, result.QualityScore, result.FallbackReason });
        }
        await File.WriteAllTextAsync(Path.Combine(output, "report.json"), JsonSerializer.Serialize(reports, new JsonSerializerOptions { WriteIndented = true }), TestContext.Current.CancellationToken);
        Assert.NotEmpty(reports); Assert.True(ready > 0, "No usable cutouts in the sample; inspect report before enabling the worker.");
    }
}
