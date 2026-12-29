using System.Net;
using System.Text.Json;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shops.Application.Abstractions;
using CoffeePeek.Shops.Infrastructure.Menu;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace CoffeePeek.Shops.Infrastructure.Tests.Menu;

public sealed class GeminiMenuVisionParserTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MapsStructuredOutputAndUsesConfiguredCredentialTransport(bool queryKey)
    {
        var handler = new StubHandler(async (request, ct) =>
        {
            Assert.Equal("https://example.test/v1beta/models/gemini-3.8-flash:generateContent", request.RequestUri!.GetLeftPart(UriPartial.Path));
            Assert.Equal(queryKey, request.RequestUri.Query.Contains("key=test-key"));
            Assert.Equal(!queryKey, request.Headers.Contains("x-goog-api-key"));
            using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var parts = payload.RootElement.GetProperty("contents")[0].GetProperty("parts");
            Assert.Equal(5, parts.GetArrayLength()); // At most four photos and the final text instruction.
            Assert.Equal("image/png", parts[0].GetProperty("inline_data").GetProperty("mime_type").GetString());
            Assert.Equal("AQID", parts[0].GetProperty("inline_data").GetProperty("data").GetString());
            var config = payload.RootElement.GetProperty("generationConfig");
            Assert.Equal("application/json", config.GetProperty("responseMimeType").GetString());
            Assert.True(config.TryGetProperty("responseSchema", out _));
            return Json(HttpStatusCode.OK, Completion("STOP", """{"drinks":[{"rawName":" Latte ","price":6.5,"confidence":null}]}"""));
        });
        var result = await Create(handler, queryKey).ParseAsync(
            Enumerable.Repeat(new MenuVisionPhoto([1, 2, 3], "image/png; charset=binary"), 5).ToArray(), TestContext.Current.CancellationToken);

        var drink = Assert.Single(Assert.IsType<MenuVisionParsed>(result.Value).Drinks);
        Assert.Equal("Latte", drink.RawName);
        Assert.Equal(6.5m, drink.Price);
        Assert.Null(drink.Confidence);
    }

    [Theory]
    [InlineData("MAX_TOKENS", "{\"drinks\":[]}")]
    [InlineData("SAFETY", "{\"drinks\":[]}")]
    [InlineData("STOP", "invalid JSON")]
    public async Task IncompleteOrInvalidOutput_DoesNotBecomeAnEmptySuccessfulMenu(string reason, string content)
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK, Completion(reason, content))));
        var result = await Create(handler).ParseAsync([new MenuVisionPhoto([1], "image/jpeg")], TestContext.Current.CancellationToken);
        Assert.IsType<MenuVisionFailure>(result.Value);
    }

    [Fact]
    public async Task CredentialIsNotCopiedFromHttpErrorsOrExceptionsToResultOrLogs()
    {
        var logs = new Mock<ILogger<GeminiMenuVisionParser>>();
        foreach (var throws in new[] { false, true })
        {
            var handler = new StubHandler((_, _) => throws
                ? throw new HttpRequestException("https://example.test?key=test-key")
                : Task.FromResult(Json(HttpStatusCode.Forbidden, "{\"error\":\"test-key\"}")));
            var result = await Create(handler, true, logs.Object).ParseAsync([new MenuVisionPhoto([1], "image/jpeg")], TestContext.Current.CancellationToken);
            Assert.DoesNotContain("test-key", Assert.IsType<MenuVisionFailure>(result.Value).Error);
        }
        foreach (var call in logs.Invocations.Where(c => c.Method.Name == nameof(ILogger.Log)))
        {
            Assert.DoesNotContain("test-key", call.Arguments[2].ToString()!);
            Assert.Null(call.Arguments[3]);
        }
    }

    [Theory]
    [InlineData("""{"error":{"code":400,"message":"API key test-key not valid","status":"INVALID_ARGUMENT","details":[{"reason":"API_KEY_INVALID"}]}}""",
        "Gemini HTTP 400 (INVALID_ARGUMENT, API_KEY_INVALID).")]
    [InlineData("""[{"error":{"message":"Unable to process input image. Please retry","status":"INVALID_ARGUMENT"}}]""",
        "Gemini HTTP 400 (INVALID_ARGUMENT, INPUT_IMAGE_REJECTED).")]
    [InlineData("""{"error":{"status":"INVALID_ARGUMENT","details":[{"fieldViolations":[{"field":"contents[0].parts[0].inline_data.mime_type","description":"test-key"}]}]}}""",
        "Gemini HTTP 400 (INVALID_ARGUMENT, contents[0].parts[0].inline_data.mime_type).")]
    [InlineData("""{"error":{"status":"TEST-KEY","details":[null,{"reason":"key test-key"},{"fieldViolations":[{"field":"https://example.test?key=test-key"}]}]}}""",
        "Gemini HTTP 400.")]
    [InlineData("""{"error":{"status":5,"details":"text"}}""", "Gemini HTTP 400.")]
    [InlineData("[]", "Gemini HTTP 400.")]
    [InlineData("<html>test-key</html>", "Gemini HTTP 400.")]
    public async Task RejectionKeepsOnlySafeProviderCodes(string body, string expected)
    {
        var logs = new Mock<ILogger<GeminiMenuVisionParser>>();
        var handler = new StubHandler((_, _) => Task.FromResult(Json(HttpStatusCode.BadRequest, body)));
        var result = await Create(handler, logger: logs.Object).ParseAsync([new MenuVisionPhoto([1], "image/jpeg")], TestContext.Current.CancellationToken);
        Assert.Equal(expected, Assert.IsType<MenuVisionFailure>(result.Value).Error);
        var log = Assert.Single(logs.Invocations, c => c.Method.Name == nameof(ILogger.Log)).Arguments[2].ToString()!;
        Assert.DoesNotContain("test-key", log, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("1 photos, 1 bytes", log);
    }

    [Fact]
    public async Task RejectionDropsCodesContainingTheKeyAndOverlongFields()
    {
        // Both values have the shape of a valid code, so only the key check and the length limit can drop them.
        var body = """{"error":{"status":"SECRETKEY1","details":[{"reason":"PREFIX_SECRETKEY1"},{"fieldViolations":[{"field":"LONG"}]}]}}"""
            .Replace("LONG", new string('a', 65));
        var handler = new StubHandler((_, _) => Task.FromResult(Json(HttpStatusCode.BadRequest, body)));
        var result = await Create(handler, apiKey: "SECRETKEY1").ParseAsync([new MenuVisionPhoto([1], "image/jpeg")], TestContext.Current.CancellationToken);
        Assert.Equal("Gemini HTTP 400.", Assert.IsType<MenuVisionFailure>(result.Value).Error);
    }

    [Fact]
    public async Task CallerCancellation_IsPropagated()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var handler = new StubHandler((_, _) => Task.FromCanceled<HttpResponseMessage>(cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Create(handler).ParseAsync([new MenuVisionPhoto([1], "image/jpeg")], cancellation.Token));
    }

    [Theory]
    [InlineData("OpenAI", typeof(OpenAiMenuVisionParser))]
    [InlineData("Gemini", typeof(GeminiMenuVisionParser))]
    public void ProviderSelection_ResolvesTheConfiguredImplementation(string provider, Type expected)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["MenuVision:Provider"] = provider }).Build();
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton<IConfiguration>(config);
        services.AddInfrastructure(config);
        using var sp = services.BuildServiceProvider();
        Assert.IsType(expected, sp.GetRequiredService<IMenuVisionParser>());
    }

    private static GeminiMenuVisionParser Create(HttpMessageHandler handler, bool queryKey = false,
        ILogger<GeminiMenuVisionParser>? logger = null, string apiKey = "test-key")
    {
        var clients = new Mock<IHttpClientFactory>();
        clients.Setup(c => c.CreateClient("gemini")).Returns(() => new HttpClient(handler));
        return new GeminiMenuVisionParser(clients.Object, Options.Create(new GeminiOptions
        {
            ApiKey = apiKey, BaseUrl = "https://example.test/v1beta", UseApiKeyQueryParameter = queryKey
        }), logger ?? NullLogger<GeminiMenuVisionParser>.Instance);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task ExplicitTemporaryRejection_IsRetriedAndCanRecover(HttpStatusCode status)
    {
        var attempts = 0;
        var handler = new StubHandler(async (request, ct) =>
        {
            Assert.True(request.Headers.Contains("x-goog-api-key"));
            Assert.Contains("inline_data", await request.Content!.ReadAsStringAsync(ct));
            if (++attempts == 1)
            {
                var unavailable = Json(status, "{\"error\":\"temporarily unavailable\"}");
                unavailable.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
                return unavailable;
            }
            return Json(HttpStatusCode.OK, Completion("STOP", """{"drinks":[{"rawName":"Latte","price":6,"confidence":null}]}"""));
        });

        var result = await Create(handler).ParseAsync([new([1], "image/png")], TestContext.Current.CancellationToken);

        Assert.Single(Assert.IsType<MenuVisionParsed>(result.Value).Drinks);
        Assert.Equal(2, attempts);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, 3)]
    [InlineData(HttpStatusCode.BadRequest, 1)]
    [InlineData(HttpStatusCode.Forbidden, 1)]
    [InlineData(HttpStatusCode.GatewayTimeout, 1)]
    public async Task RetriesAreBoundedAndPermanentRejectionsAreNotRetried(HttpStatusCode status, int expected)
    {
        var attempts = 0;
        var handler = new StubHandler((_, _) =>
        {
            attempts++;
            var response = Json(status, "{\"error\":\"test-key\"}");
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
            return Task.FromResult(response);
        });

        var result = await Create(handler).ParseAsync([new([1], "image/jpeg")], TestContext.Current.CancellationToken);

        Assert.DoesNotContain("test-key", Assert.IsType<MenuVisionFailure>(result.Value).Error);
        Assert.Equal(expected, attempts);
    }

    [Fact]
    public async Task ProviderRetryAfterBeyondOperationBudget_DoesNotWaitOrRepeatThePaidRequest()
    {
        var attempts = 0;
        var handler = new StubHandler((_, _) =>
        {
            attempts++;
            var response = Json(HttpStatusCode.ServiceUnavailable, "{\"error\":\"temporarily unavailable\"}");
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromHours(1));
            return Task.FromResult(response);
        });

        var result = await Create(handler).ParseAsync([new([1], "image/jpeg")], TestContext.Current.CancellationToken);

        Assert.Equal("Gemini HTTP 503.", Assert.IsType<MenuVisionFailure>(result.Value).Error);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task AmbiguousTimeout_IsNotRetried()
    {
        var attempts = 0;
        var handler = new StubHandler((_, _) =>
        {
            attempts++;
            throw new TaskCanceledException("upstream timeout");
        });

        var result = await Create(handler).ParseAsync([new([1], "image/jpeg")], TestContext.Current.CancellationToken);

        Assert.Contains("timed out", Assert.IsType<MenuVisionFailure>(result.Value).Error);
        Assert.Equal(1, attempts);
    }

    [Theory]
    [InlineData("STOP", true)]
    [InlineData("MAX_TOKENS", false)]
    [InlineData("SAFETY", false)]
    [InlineData(null, false)]
    public async Task StreamedCompletion_CombinesFragmentsAndRequiresFinalStop(string? reason, bool success)
    {
        var body = ": heartbeat\n\ndata: " + Completion(null, "{\"drinks\":[{\"rawName\":\"Lat") +
            "\n\ndata: " + Completion(reason, "te\",\"price\":6,\"confidence\":null}]}") +
            "\n\ndata: {\"usageMetadata\":{}}\n\n";
        var attempts = 0;
        var handler = new StubHandler((request, _) =>
        {
            attempts++;
            Assert.Equal("1", Assert.Single(request.Headers.GetValues("x-coffeepeek-gemini-stream")));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent(body, System.Text.Encoding.UTF8, "text/event-stream") });
        });
        var result = await Create(handler).ParseAsync([new([1], "image/png")], TestContext.Current.CancellationToken);
        if (success) Assert.Equal("Latte", Assert.Single(Assert.IsType<MenuVisionParsed>(result.Value).Drinks).RawName);
        else Assert.IsType<MenuVisionFailure>(result.Value);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task InterruptedStream_IsNotReplayedOrAcceptedAsAnEmptyMenu()
    {
        var attempts = 0;
        var handler = new StubHandler((_, _) =>
        {
            attempts++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent("data: {\"candidates\":[", System.Text.Encoding.UTF8, "text/event-stream") });
        });
        var result = await Create(handler).ParseAsync([new([1], "image/png")], TestContext.Current.CancellationToken);
        Assert.IsType<MenuVisionFailure>(result.Value);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task CallerCanCancelWhileAStreamIsWaitingForMoreChunks()
    {
        var pipe = new System.IO.Pipelines.Pipe();
        var attempts = 0;
        var handler = new StubHandler((_, _) =>
        {
            attempts++;
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(pipe.Reader.AsStream()) };
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/event-stream");
            return Task.FromResult(response);
        });
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var pending = Create(handler).ParseAsync([new([1], "image/png")], cancellation.Token);
        await pipe.Writer.WriteAsync(System.Text.Encoding.UTF8.GetBytes(": heartbeat\n\n"), cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        await pipe.Writer.CompleteAsync();
        Assert.Equal(1, attempts);
    }

    private static string Completion(string? reason, string content) => JsonSerializer.Serialize(new
    {
        candidates = new[] { new { finishReason = reason, content = new { parts = new object[]
        {
            new { text = "internal reasoning", thought = true }, new { text = content }
        } } } }
    });

    private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status)
        { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request, cancellationToken);
    }
}
