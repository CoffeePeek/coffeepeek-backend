using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using CoffeePeek.Account.Infrastructure.Identity;
using Google.Apis.Auth;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Moq;

namespace CoffeePeek.Account.Infrastructure.Tests.Identity;

public sealed class GoogleSigningKeysTests : IDisposable
{
    private readonly RSA rsa = RSA.Create(2048);
    private readonly RSAParameters publicKey;
    private RsaSecurityKey Key => new(rsa) { KeyId = "google-test-key" };
    private readonly GoogleJsonWebSignature.ValidationSettings settings = new() { Audience = ["coffeepeek-test"] };

    public GoogleSigningKeysTests()
    {
        // OpenSSL may generate the RSA key lazily. Keep fixture CPU work outside
        // the production HTTP timeout that the fake download is meant to exercise.
        publicKey = rsa.ExportParameters(false);
    }

    [Theory]
    [InlineData("https://accounts.google.com")]
    [InlineData("accounts.google.com")]
    public async Task ValidSignedToken_UsesCacheAndPreservesGoogleClaims(string issuer)
    {
        var handler = new ReplyHandler((_, _) => Task.FromResult(KeysResponse()));
        var validator = new GoogleIdTokenValidator(Cache(handler));
        var token = Token(issuer: issuer);
        var result = await validator.ValidateAsync(token, settings, TestContext.Current.CancellationToken);
        await validator.ValidateAsync(token, settings, TestContext.Current.CancellationToken);
        Assert.Equal("google-subject", result.Subject);
        Assert.Equal("test@example.com", result.Email);
        Assert.True(result.EmailVerified);
        Assert.Equal(1, handler.Count);
        Assert.Equal(GoogleSigningKeys.CertificatesUrl, handler.LastUrl);
    }

    [Theory]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("expired")]
    [InlineData("future")]
    [InlineData("unsigned")]
    [InlineData("missing-subject")]
    [InlineData("missing-iat")]
    [InlineData("missing-exp")]
    [InlineData("malformed")]
    [InlineData("oversized")]
    public async Task InvalidClaims_DoNotFetchKeys(string kind)
    {
        var handler = new ReplyHandler((_, _) => throw new InvalidOperationException("Network must not be used"));
        var validator = new GoogleIdTokenValidator(Cache(handler));
        var token = kind switch
        {
            "malformed" => "not-a-token",
            "oversized" => new string('a', 10001),
            _ => Token(kind)
        };
        await Assert.ThrowsAsync<InvalidJwtException>(() => validator.ValidateAsync(token, settings, TestContext.Current.CancellationToken));
        Assert.Equal(0, handler.Count);
    }

    [Fact]
    public async Task ForeignSignature_IsRejectedEvenWithValidClaimsAndMatchingKid()
    {
        using var other = new GoogleSigningKeysTests();
        var validator = new GoogleIdTokenValidator(Cache(new ReplyHandler((_, _) => Task.FromResult(KeysResponse()))));
        await Assert.ThrowsAsync<InvalidJwtException>(() => validator.ValidateAsync(other.Token(), settings, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ConcurrentCallersShareRefresh_OneCancellationDoesNotCancelOthers()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new ReplyHandler(async (_, ct) => { await release.Task.WaitAsync(ct); return KeysResponse(); });
        var cache = Cache(handler);
        using var cancelled = new CancellationTokenSource();
        var abandoned = cache.GetAsync(Key.KeyId, cancelled.Token);
        var surviving = cache.GetAsync(Key.KeyId, TestContext.Current.CancellationToken);
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned);
        release.SetResult();
        Assert.Single(await surviving);
        Assert.Equal(1, handler.Count);
    }

    [Fact]
    public async Task HungDownloadIsCancelled_TheNextAttemptCanSucceed()
    {
        var observedCancellation = false;
        var handler = new ReplyHandler(async (attempt, ct) =>
        {
            if (attempt == 1)
            {
                try { await Task.Delay(Timeout.InfiniteTimeSpan, ct); }
                catch (OperationCanceledException) { observedCancellation = true; throw; }
            }
            return KeysResponse();
        });
        var service = new GoogleAuthService(Microsoft.Extensions.Options.Options.Create(new OAuthGoogleOptions { ClientId = "coffeepeek-test" }),
            NullLogger<GoogleAuthService>.Instance, new GoogleIdTokenValidator(Cache(handler)));
        Assert.NotNull(await service.ValidateIdTokenAsync(Token(), TestContext.Current.CancellationToken));
        Assert.True(observedCancellation);
        Assert.Equal(2, handler.Count);
    }

    [Fact]
    public async Task ConnectTimeoutIsRetriedDuringSignIn()
    {
        var handler = new ReplyHandler((attempt, _) => attempt == 1
            ? throw ConnectTimeout() : Task.FromResult(KeysResponse()));
        var service = new GoogleAuthService(Microsoft.Extensions.Options.Options.Create(new OAuthGoogleOptions { ClientId = "coffeepeek-test" }),
            NullLogger<GoogleAuthService>.Instance, new GoogleIdTokenValidator(Cache(handler)));
        Assert.NotNull(await service.ValidateIdTokenAsync(Token(), TestContext.Current.CancellationToken));
        Assert.Equal(2, handler.Count);
    }

    [Fact]
    public async Task ConnectTimeoutDoesNotFaultTheRefreshService()
    {
        var handler = new ReplyHandler((_, _) => throw ConnectTimeout());
        using var service = new GoogleSigningKeysRefreshService(Cache(handler),
            Microsoft.Extensions.Options.Options.Create(new OAuthGoogleOptions { ClientId = "coffeepeek-test" }),
            NullLogger<GoogleSigningKeysRefreshService>.Instance);
        await service.StartAsync(TestContext.Current.CancellationToken);
        // The loop must still be waiting for its next tick; a fault here would stop the Account host.
        await Assert.ThrowsAsync<TimeoutException>(() =>
            service.ExecuteTask!.WaitAsync(TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken));
        Assert.False(service.ExecuteTask!.IsCompleted);
        Assert.Equal(1, handler.Count);
        await service.StopAsync(TestContext.Current.CancellationToken);
    }

    // SocketsHttpHandler.ConnectTimeout surfaces as a cancellation although no caller token was cancelled.
    private static TaskCanceledException ConnectTimeout() =>
        new("The operation was canceled.", new TimeoutException("A connection could not be established within the configured ConnectTimeout."));

    [Fact]
    public async Task FailedProactiveRefreshKeepsUnexpiredKeys_ButExpiredKeysAreNeverUsed()
    {
        var clock = new MutableClock();
        var handler = new ReplyHandler((attempt, _) => attempt == 1
            ? Task.FromResult(KeysResponse()) : throw new HttpRequestException("transport reset"));
        var cache = Cache(handler, clock);
        await cache.GetAsync(Key.KeyId, TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromMinutes(49));
        await Assert.ThrowsAsync<HttpRequestException>(() => cache.RefreshIfNeededAsync(TestContext.Current.CancellationToken));
        Assert.Single(await cache.GetAsync(Key.KeyId, TestContext.Current.CancellationToken));
        clock.Advance(TimeSpan.FromMinutes(12));
        await Assert.ThrowsAsync<HttpRequestException>(() => cache.GetAsync(Key.KeyId, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UnknownKidRefreshIsThrottled_ThenLoadsRotatedKeys()
    {
        var clock = new MutableClock();
        var handler = new ReplyHandler((attempt, _) => Task.FromResult(KeysResponse(attempt == 1 ? Key.KeyId : "rotated")));
        var cache = Cache(handler, clock);
        await cache.GetAsync(Key.KeyId, TestContext.Current.CancellationToken);
        await cache.GetAsync("rotated", TestContext.Current.CancellationToken);
        Assert.Equal(1, handler.Count);
        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal("rotated", Assert.Single(await cache.GetAsync("rotated", TestContext.Current.CancellationToken)).KeyId);
        Assert.Equal(2, handler.Count);
    }

    [Fact]
    public async Task CacheHonorsGoogleMaxAgeAndAgeHeaders()
    {
        var clock = new MutableClock();
        var handler = new ReplyHandler((_, _) =>
        {
            var response = KeysResponse();
            response.Headers.CacheControl = new CacheControlHeaderValue { MaxAge = TimeSpan.FromSeconds(60) };
            response.Headers.Age = TimeSpan.FromSeconds(50);
            return Task.FromResult(response);
        });
        var cache = Cache(handler, clock);
        await cache.GetAsync(Key.KeyId, TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromSeconds(11));
        await cache.GetAsync(Key.KeyId, TestContext.Current.CancellationToken);
        Assert.Equal(2, handler.Count);
    }

    private GoogleSigningKeys Cache(ReplyHandler handler, TimeProvider? clock = null)
    {
        var clients = new Mock<IHttpClientFactory>();
        clients.Setup(c => c.CreateClient(GoogleSigningKeys.HttpClientName)).Returns(() => new HttpClient(handler, false));
        return new GoogleSigningKeys(clients.Object, clock ?? TimeProvider.System);
    }

    private HttpResponseMessage KeysResponse(string? kid = null)
    {
        var key = publicKey;
        var json = JsonSerializer.Serialize(new { keys = new[] { new
        {
            kty = "RSA", kid = kid ?? Key.KeyId, use = "sig", alg = "RS256",
            n = Base64UrlEncoder.Encode(key.Modulus), e = Base64UrlEncoder.Encode(key.Exponent)
        } } });
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
    }

    private string Token(string? kind = null, string issuer = "https://accounts.google.com")
    {
        var claims = new Dictionary<string, object> { ["email"] = "test@example.com", ["email_verified"] = true };
        if (kind != "missing-subject") claims["sub"] = "google-subject";
        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = kind == "issuer" ? "https://attacker.invalid" : issuer,
            Audience = kind == "audience" ? "another-client" : "coffeepeek-test", Claims = claims,
            IssuedAt = kind == "missing-iat" ? null : DateTime.UtcNow.AddMinutes(kind == "future" ? 5 : -10),
            Expires = kind == "missing-exp" ? null : DateTime.UtcNow.AddMinutes(kind == "expired" ? -5 : 10),
            SigningCredentials = kind == "unsigned" ? null : new SigningCredentials(Key, SecurityAlgorithms.RsaSha256)
        });
    }

    public void Dispose() => rsa.Dispose();

    private sealed class ReplyHandler(Func<int, CancellationToken, Task<HttpResponseMessage>> reply) : HttpMessageHandler
    {
        public int Count;
        public string? LastUrl;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastUrl = request.RequestUri!.ToString();
            return reply(Interlocked.Increment(ref Count), ct);
        }
    }

    private sealed class MutableClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan time) => now += time;
    }
}
