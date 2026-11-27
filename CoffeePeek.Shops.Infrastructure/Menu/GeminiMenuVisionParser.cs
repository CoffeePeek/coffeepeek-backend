using System.Net.Http.Json;
using System.Net;
using System.Text.Json;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shops.Application.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenTelemetry;

namespace CoffeePeek.Shops.Infrastructure.Menu;

public sealed class GeminiMenuVisionParser(IHttpClientFactory clients, IOptions<GeminiOptions> options,
    ILogger<GeminiMenuVisionParser> logger) : IMenuVisionParser
{
    public async Task<MenuVisionParseResult> ParseAsync(IReadOnlyList<MenuVisionPhoto> photos, CancellationToken ct = default)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.ApiKey))
            return new MenuVisionFailure("Gemini API key is not configured.");
        if (photos.Count == 0)
            return new MenuVisionFailure("No menu photos supplied.");

        var parts = new List<object>();
        foreach (var photo in photos.Take(4))
            parts.Add(new { inline_data = new
            {
                mime_type = string.IsNullOrWhiteSpace(photo.ContentType) ? "image/jpeg" : photo.ContentType.Split(';')[0].Trim(),
                data = Convert.ToBase64String(photo.Bytes)
            } });
        parts.Add(new { text = "Extract coffee drinks from this cafe menu photo. Ignore food, desserts and merch. " +
            "Prices are Belarusian rubles (BYN) unless another currency is explicit. " +
            "rawName is the printed drink name. Extract the price, not serving sizes. Return JSON only." });

        var payload = new
        {
            contents = new[] { new { role = "user", parts } },
            generationConfig = new
            {
                responseMimeType = "application/json", responseSchema = Schema,
                maxOutputTokens = 8192, thinkingConfig = new { thinkingLevel = "low" }
            }
        };
        var url = $"{settings.BaseUrl.TrimEnd('/')}/models/{Uri.EscapeDataString(settings.Model)}:generateContent";
        if (settings.UseApiKeyQueryParameter)
            url += "?key=" + Uri.EscapeDataString(settings.ApiKey);

        try
        {
            // One deadline covers all attempts. Retry only an explicit rejection by the provider;
            // a timeout or connection failure may already have incurred a paid generation.
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
            var requestToken = deadline.Token;
            using var client = clients.CreateClient("gemini");
            // The legacy relay needs a query credential. Never capture its URL in outbound traces.
            using var instrumentation = SuppressInstrumentationScope.Begin();
            using var response = await SendAsync(client, payload, url, settings, requestToken);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(requestToken);
                logger.LogError("Gemini menu parse HTTP {StatusCode}", (int)response.StatusCode);
                return new MenuVisionFailure(body.Contains("location is not supported", StringComparison.OrdinalIgnoreCase)
                    ? "Gemini is unavailable from this server location. Configure a supported egress or trusted relay."
                    : $"Gemini HTTP {(int)response.StatusCode}.");
            }

            using var completion = JsonDocument.Parse(await response.Content.ReadAsStringAsync(requestToken));
            if (!completion.RootElement.TryGetProperty("candidates", out var candidates) || candidates.GetArrayLength() == 0)
                return new MenuVisionFailure("Gemini did not return a menu result.");
            var candidate = candidates[0];
            if (!candidate.TryGetProperty("finishReason", out var reason) || reason.GetString() != "STOP")
                return new MenuVisionFailure("Gemini did not complete the menu result.");

            var content = candidate.GetProperty("content").GetProperty("parts").EnumerateArray()
                .Where(p => (!p.TryGetProperty("thought", out var thought) || thought.ValueKind != JsonValueKind.True) &&
                    p.TryGetProperty("text", out _))
                .Select(p => p.GetProperty("text").GetString());
            using var parsed = JsonDocument.Parse(string.Concat(content));
            var drinks = new List<VisionDrinkLine>();
            foreach (var row in parsed.RootElement.GetProperty("drinks").EnumerateArray())
            {
                var name = row.GetProperty("rawName").GetString()?.Trim();
                if (string.IsNullOrWhiteSpace(name)) continue;
                var price = row.GetProperty("price");
                var confidence = row.GetProperty("confidence");
                drinks.Add(new VisionDrinkLine(name, price.ValueKind == JsonValueKind.Null ? null : price.GetDecimal(),
                    confidence.ValueKind == JsonValueKind.Null ? null : confidence.GetDouble()));
            }
            logger.LogInformation("Gemini menu parse succeeded: {DrinkCount} drinks from {PhotoCount} photos", drinks.Count, Math.Min(4, photos.Count));
            return new MenuVisionParsed(drinks);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is OperationCanceledException or Polly.Timeout.TimeoutRejectedException)
        {
            logger.LogWarning("Gemini menu parse timed out");
            return new MenuVisionFailure("Gemini request timed out.");
        }
        catch (Exception ex)
        {
            // Network exception messages and upstream bodies can contain the query credential.
            logger.LogError("Gemini menu parse failed ({FailureType})", ex.GetType().Name);
            return new MenuVisionFailure($"Gemini request failed ({ex.GetType().Name}).");
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpClient client, object payload, string url,
        GeminiOptions settings, CancellationToken ct)
    {
        const int maxAttempts = 3;
        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(payload) };
            if (!settings.UseApiKeyQueryParameter)
                request.Headers.Add("x-goog-api-key", settings.ApiKey);
            var response = await client.SendAsync(request, ct);
            if (attempt == maxAttempts || response.StatusCode is not
                (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable))
                return response;

            var delay = response.Headers.RetryAfter?.Delta ??
                (response.Headers.RetryAfter?.Date is { } date ? date - DateTimeOffset.UtcNow :
                    TimeSpan.FromMilliseconds(500 * attempt));
            // Do not retry sooner than requested or wait beyond this operation's deadline.
            if (delay > TimeSpan.FromSeconds(settings.TimeoutSeconds)) return response;
            logger.LogWarning("Gemini menu parse HTTP {StatusCode}; retrying after attempt {Attempt} of {MaxAttempts}",
                (int)response.StatusCode, attempt, maxAttempts);
            response.Dispose();
            await Task.Delay(delay > TimeSpan.Zero ? delay : TimeSpan.Zero, ct);
        }
    }

    private static readonly object Schema = new
    {
        type = "OBJECT",
        properties = new
        {
            drinks = new
            {
                type = "ARRAY", items = new
                {
                    type = "OBJECT", properties = new
                    {
                        rawName = new { type = "STRING" },
                        price = new { type = "NUMBER", nullable = true },
                        confidence = new { type = "NUMBER", nullable = true }
                    },
                    required = new[] { "rawName", "price", "confidence" }
                }
            }
        },
        required = new[] { "drinks" }
    };
}
