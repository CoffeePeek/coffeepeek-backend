using System.Net.Http.Headers;
using CoffeePeek.MediaService.Configuration;
using Microsoft.Extensions.Options;

namespace CoffeePeek.MediaService.Services.CoffeeCutouts;

public sealed class CoffeeBackgroundSegmenter(HttpClient http, IOptions<CoffeeCutoutOptions> options) : ICoffeeBackgroundSegmenter
{
    public async Task<byte[]> MaskAsync(byte[] png, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, options.Value.SegmenterEndpoint.TrimEnd('/') + "/mask");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.SegmenterToken);
        request.Content = new ByteArrayContent(png);
        request.Content.Headers.ContentType = new("image/png");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable && response.Headers.RetryAfter is not null)
            throw new CoffeeSegmenterBusyException("Segmentation worker is busy.");
        if (response.StatusCode == System.Net.HttpStatusCode.UnprocessableEntity)
            throw new InvalidDataException("Segmentation rejected the image.");
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentType?.MediaType != "image/png") throw new InvalidDataException("Invalid segmentation response.");
        await using var buffer = new CoffeeCutoutBuffer(4 * 1024 * 1024);
        await response.Content.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }
}
