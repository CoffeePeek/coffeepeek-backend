using System.Net;
using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.Shops.Infrastructure.Attribution;
using Microsoft.Extensions.Options;
namespace CoffeePeek.Shops.Infrastructure.Tests.Attribution;

public sealed class AttributionCaptureClientTests
{
    private readonly AttributionDeliveryOptions options = new() { Enabled = true, Host = "https://eu.i.posthog.com", ProjectToken = "phc_test_only", RequestTimeoutSeconds = 1 };
    private static Dictionary<Guid, string> Events()
    {
        var id = Guid.NewGuid();
        return new()
        {
            [id] = "{\"uuid\":\"" + id + "\"}"
        };
    }
    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"results\":[]}")]
    [InlineData("{\"results\":{},\"results\":{}}")]
    public async Task MalformedSuccessResponseIsTerminal(string body)
    {
        using var transport = new AttributionTestTransport { Reply = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) }) };
        var result = await new AttributionCaptureClient(transport, Options.Create(options), TimeProvider.System).SendAsync(Guid.NewGuid(), 1, Events(), TestContext.Current.CancellationToken);
        Assert.Equal("dropped", Assert.Single(result.Outcomes).State);
        Assert.Equal("invalid_ack", result.Outcomes[0].Code);
    }
    [Fact]
    public async Task DuplicateUuidResultsCannotProduceAnAmbiguousAcceptedReceipt()
    {
        var events = Events();
        var id = events.Keys.Single();
        var body = "{\"results\":{\"" + id + "\":{\"result\":\"ok\"},\"" + id + "\":{\"result\":\"retry\"}}}";
        using var transport = new AttributionTestTransport { Reply = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) }) };
        var result = await new AttributionCaptureClient(transport, Options.Create(options), TimeProvider.System).SendAsync(Guid.NewGuid(), 1, events, TestContext.Current.CancellationToken);
        Assert.Equal("invalid_ack", Assert.Single(result.Outcomes).Code);
    }
    [Fact]
    public async Task TimeoutIncludesResponseBodyAfterHeadersArrive()
    {
        using var transport = new AttributionTestTransport { Reply = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new BlockingStream()) }) };
        var result = await new AttributionCaptureClient(transport, Options.Create(options), TimeProvider.System)
            .SendAsync(Guid.NewGuid(), 1, Events(), TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal("pending", Assert.Single(result.Outcomes).State);
        Assert.Equal("network_retry", result.Outcomes[0].Code);
    }
    [Theory]
    [InlineData("")]
    [InlineData("http://eu.i.posthog.com")]
    [InlineData("https://user:pass@eu.i.posthog.com")]
    [InlineData("https://eu.i.posthog.com/path")]
    [InlineData("https://eu.i.posthog.com/?token=x")]
    public void InvalidOrMissingOptionalHostDoesNotThrowAtStartup(string host)
    {
        options.Host = host;
        Assert.False(options.TryGetEndpoint(out _));
    }
    [Fact]
    public void PersonalApiKeyIsNotAnIngestionCredential()
    {
        options.ProjectToken = "phx_test_only";
        Assert.False(options.TryGetEndpoint(out _));
    }
    [Fact]
    public async Task RetryAfterDeltaStartsWhenResponseArrives()
    {
        var clock = new AttributionTestClock();
        var startedAt = clock.Now;
        using var transport = new AttributionTestTransport
        {
            Reply = _ =>
            {
                clock.Advance(TimeSpan.FromSeconds(10));
                var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(2));
                return Task.FromResult(response);
            }
        };
        var result = await new AttributionCaptureClient(transport, Options.Create(options), clock).SendAsync(Guid.NewGuid(), 1, Events(), TestContext.Current.CancellationToken);
        Assert.Equal(startedAt.AddSeconds(130), result.RetryAfterUtc);
    }
    private sealed class BlockingStream : Stream
    {
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException(); set => throw new NotSupportedException();
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            await Task.Delay(Timeout.Infinite, ct);
            return 0;
        }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException(); public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException(); public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
