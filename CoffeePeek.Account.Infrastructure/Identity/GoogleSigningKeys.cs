using System.Net.Http.Headers;
using Microsoft.IdentityModel.Tokens;

namespace CoffeePeek.Account.Infrastructure.Identity;

/// <summary>Process-wide, bounded cache of Google's public signing keys.</summary>
public sealed class GoogleSigningKeys(IHttpClientFactory clients, TimeProvider clock)
{
    public const string HttpClientName = "google-signing-keys";
    public const string CertificatesUrl = "https://www.googleapis.com/oauth2/v3/certs";
    private readonly object gate = new();
    private IReadOnlyList<SecurityKey> keys = [];
    private DateTimeOffset expiresAt;
    private DateTimeOffset refreshAt;
    private DateTimeOffset fetchedAt;
    private Task<IReadOnlyList<SecurityKey>>? refresh;

    public Task<IReadOnlyList<SecurityKey>> GetAsync(string keyId, CancellationToken ct) => GetAsync(keyId, false, ct);
    public Task<IReadOnlyList<SecurityKey>> RefreshIfNeededAsync(CancellationToken ct) => GetAsync(null, true, ct);

    private Task<IReadOnlyList<SecurityKey>> GetAsync(string? keyId, bool proactive, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (gate)
        {
            var now = clock.GetUtcNow();
            // Unknown kids may trigger key-rotation refresh, but never one fetch per attacker token.
            if (keys.Count > 0 && now < (proactive ? refreshAt : expiresAt) &&
                (keyId is null || keys.Any(k => k.KeyId == keyId) || now < fetchedAt.AddSeconds(30)))
                return Task.FromResult(keys);

            if (refresh is null || refresh.IsCompleted)
                refresh = FetchAsync();
            // One caller disconnecting must not cancel the shared refresh for other callers.
            return refresh.WaitAsync(ct);
        }
    }

    private async Task<IReadOnlyList<SecurityKey>> FetchAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        using var client = clients.CreateClient(HttpClientName);
        try
        {
            using var response = await client.GetAsync(CertificatesUrl, timeout.Token);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync(timeout.Token);
            IReadOnlyList<SecurityKey> downloaded;
            try
            {
                downloaded = new JsonWebKeySet(json).Keys
                    .Where(k => k.Kty == "RSA" && !string.IsNullOrWhiteSpace(k.Kid) &&
                        !string.IsNullOrEmpty(k.N) && !string.IsNullOrEmpty(k.E) &&
                        (string.IsNullOrEmpty(k.Use) || k.Use == "sig") &&
                        (string.IsNullOrEmpty(k.Alg) || k.Alg == SecurityAlgorithms.RsaSha256))
                    .Cast<SecurityKey>().ToArray();
            }
            catch (Exception ex) when (ex is ArgumentException or System.Text.Json.JsonException)
            {
                throw new HttpRequestException("Google returned invalid signing-key metadata.");
            }
            if (downloaded.Count == 0)
                throw new HttpRequestException("Google returned no RSA signing keys.");

            var lifetime = CacheLifetime(response.Headers.CacheControl, response.Headers.Age);
            lock (gate)
            {
                keys = downloaded;
                fetchedAt = clock.GetUtcNow();
                expiresAt = fetchedAt + lifetime;
                refreshAt = fetchedAt + lifetime * 0.8;
            }
            return downloaded;
        }
        catch (OperationCanceledException ex)
        {
            // No caller token reaches this shared fetch, so cancellation is always a timeout: either the budget
            // above or SocketsHttpHandler.ConnectTimeout, which does not cancel our token.
            // The HTTP operation has stopped before a retry can begin.
            throw new TimeoutException("Google signing-key request exceeded its time budget.", ex);
        }
    }

    private static TimeSpan CacheLifetime(CacheControlHeaderValue? cache, TimeSpan? age)
    {
        if (cache?.NoStore == true || cache?.NoCache == true) return TimeSpan.Zero;
        var seconds = ((cache?.MaxAge ?? TimeSpan.FromHours(1)) - (age ?? TimeSpan.Zero)).TotalSeconds;
        return TimeSpan.FromSeconds(Math.Clamp(seconds, 0, 3600));
    }
}
