using System.Net;
using System.Text;
using System.Text.Json;
namespace CoffeePeek.Shops.Infrastructure.Tests.Attribution;

internal sealed class AttributionTestTransport : HttpMessageHandler, IHttpClientFactory
{
    private readonly HttpClient client;
    public AttributionTestTransport()
    {
        client = new HttpClient(this, disposeHandler: false);
    }
    public List<Request> Requests { get; } = [];
    public Func<Request, Task<HttpResponseMessage>>? Reply
    {
        get; set;
    }
    public HttpClient CreateClient(string name) => client;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = await request.Content!.ReadAsStringAsync(ct);
        var entry = new Request(Guid.Parse(request.Headers.GetValues("PostHog-Request-Id").Single()),
            int.Parse(request.Headers.GetValues("PostHog-Attempt").Single()), request.Headers.GetValues("PostHog-Request-Timestamp").Single(), body,
            request.RequestUri!, request.Headers.Authorization?.Scheme, request.Headers.GetValues("PostHog-Sdk-Info").Single());
        Requests.Add(entry);
        return Reply == null ? Ack(entry, "ok") : await Reply(entry);
    }
    public static HttpResponseMessage Ack(Request request, params string[] states)
    {
        using var json = JsonDocument.Parse(request.Body);
        var ids = json.RootElement.GetProperty("batch").EnumerateArray().Select(x => x.GetProperty("uuid").GetGuid()).ToArray();
        var results = ids.Select((id, i) => (id, result: states[Math.Min(i, states.Length - 1)]))
            .ToDictionary(x => x.id.ToString(), x => new { result = x.result });
        return new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                results
            }), Encoding.UTF8, "application/json")
        };
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            client.Dispose();
        base.Dispose(disposing);
    }
    public sealed record Request(Guid RequestId, int Attempt, string Timestamp, string Body, Uri Endpoint, string? Scheme, string SdkInfo);
}
