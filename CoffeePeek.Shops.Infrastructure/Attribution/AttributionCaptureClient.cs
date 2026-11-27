using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CoffeePeek.Shops.Application.Features.Attribution;
using Microsoft.Extensions.Options;
namespace CoffeePeek.Shops.Infrastructure.Attribution;

/// <summary>Direct Capture v1 transport with bounded response parsing and no SDK or HTTP retry queue.</summary>
public sealed class AttributionCaptureClient(IHttpClientFactory factory, IOptions<AttributionDeliveryOptions> options, TimeProvider clock) : IAttributionCaptureClient
{
    public const string HttpClientName = "attribution-posthog";
    public async Task<AttributionCaptureResult> SendAsync(Guid requestId, int attempt, IReadOnlyDictionary<Guid, string> events, CancellationToken ct)
    {
        if (events.Count is < 1 or > 50)
            throw new InvalidOperationException("Invalid capture batch size.");
        AttributionCaptureResult All(string state, string code, int? status = null, DateTimeOffset? retry = null) =>
            new(events.Keys.Select(id => new AttributionDeliveryOutcome(id, state, code, status)).ToArray(), retry);
        if (!options.Value.TryGetEndpoint(out var endpoint))
            return All("pending", "configuration_unavailable");
        var now = clock.GetUtcNow();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(options.Value.RequestTimeoutSeconds, 1, 30)));
        var attemptToken = deadline.Token;
        var body = JsonSerializer.Serialize(new
        {
            created_at = now.ToString("O", CultureInfo.InvariantCulture),
            batch = events.Values.Select(x => JsonSerializer.Deserialize<JsonElement>(x)).ToArray()
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.ProjectToken);
        request.Headers.UserAgent.ParseAdd("CoffeePeek-Attribution/1.0.0");
        request.Headers.Add("PostHog-Sdk-Info", "coffeepeek-outbox/1.0.0");
        request.Headers.Add("PostHog-Request-Id", requestId.ToString());
        request.Headers.Add("PostHog-Attempt", attempt.ToString(CultureInfo.InvariantCulture));
        request.Headers.Add("PostHog-Request-Timestamp", now.ToString("O", CultureInfo.InvariantCulture));
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        try
        {
            using var response = await factory.CreateClient(HttpClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, attemptToken);
            var status = (int)response.StatusCode;
            var receivedAt = clock.GetUtcNow();
            var retryAfter = response.Headers.RetryAfter?.Delta is { } delta ? receivedAt.Add(delta > TimeSpan.FromDays(7) ? TimeSpan.FromDays(7) : delta) : response.Headers.RetryAfter?.Date;
            if (status is 404 or 408 or 429 or 500 or 502 or 503 or 504)
                return All("pending", "http_retry", status, retryAfter);
            if (status != 200)
                return All("dropped", "http_terminal", status);
            // No unbounded ReadAsStringAsync; malformed 2xx is terminal, never a fabricated ACK.
            if (response.Content.Headers.ContentLength > 65536)
                return All("dropped", "invalid_ack", status);
            await using var stream = await response.Content.ReadAsStreamAsync(attemptToken);
            using var memory = new MemoryStream();
            var buffer = new byte[4096];
            int read;
            while ((read = await stream.ReadAsync(buffer, attemptToken)) > 0)
            {
                if (memory.Length + read > 65536)
                    return All("dropped", "invalid_ack", status);
                memory.Write(buffer, 0, read);
            }
            using var document = JsonDocument.Parse(memory.ToArray());
            if (document.RootElement.ValueKind != JsonValueKind.Object || document.RootElement.EnumerateObject().Count(x => x.Name == "results") != 1 || !document.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Object)
                return All("dropped", "invalid_ack", status);
            var acknowledgements = new Dictionary<Guid, string>();
            foreach (var property in results.EnumerateObject())
            {
                if (!Guid.TryParse(property.Name, out var id) || acknowledgements.ContainsKey(id) ||
                    property.Value.ValueKind != JsonValueKind.Object || !property.Value.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.String)
                    return All("dropped", "invalid_ack", status);
                acknowledgements[id] = result.GetString()!;
            }
            return new(events.Keys.Select(id => acknowledgements.GetValueOrDefault(id) switch
            {
                "ok" => new AttributionDeliveryOutcome(id, "accepted", "ok", status),
                "warning" => new AttributionDeliveryOutcome(id, "accepted", "warning", status),
                "drop" => new AttributionDeliveryOutcome(id, "dropped", "posthog_drop", status),
                "retry" => new AttributionDeliveryOutcome(id, "pending", "posthog_retry", status),
                _ => new AttributionDeliveryOutcome(id, "dropped", "invalid_ack", status)
            }).ToArray(), retryAfter);
        }
        catch (JsonException) { return All("dropped", "invalid_ack", 200); }
        catch (Exception ex) when (ex is HttpRequestException or IOException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return All("pending", "network_retry");
        }
    }
}
