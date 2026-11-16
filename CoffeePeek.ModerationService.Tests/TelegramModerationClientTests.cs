using System.Net;
using System.Text.Json;
using CoffeePeek.Contract.Events.Moderation;
using CoffeePeek.Moderation.Infrastructure.Notifications;
using CoffeePeek.Shared.Auth.Options;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;

namespace CoffeePeek.ModerationService.Tests;

public class TelegramModerationClientTests
{
    [Theory]
    [InlineData("123456:fake-test-token")]
    [InlineData("test-token")]
    public async Task SendAsync_PostsChatAndSubmissionDetails(string token)
    {
        var handler = new ReplyHandler(HttpStatusCode.OK, "{\"ok\":true,\"result\":{\"message_id\":42,\"chat\":{\"id\":-123}}}");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.telegram.org/") };
        var client = CreateClient(http, new TelegramModerationOptions { BotToken = token, ChatId = "-123" });
        var id = Guid.NewGuid();

        await client.SendAsync(new ModerationSubmissionCreated(ModerationSubmissionKind.Shop, id, null,
            "  Test\n Cafe ", Details: "Main street"), TestContext.Current.CancellationToken);

        handler.Url.Should().Be($"https://api.telegram.org/bot{token}/sendMessage");
        handler.Authorization.Should().BeNull();
        using var body = JsonDocument.Parse(handler.Body!);
        body.RootElement.GetProperty("chat_id").GetString().Should().Be("-123");
        var message = body.RootElement.GetProperty("text").GetString();
        message.Should().Contain(id.ToString()).And.Contain("Test Cafe").And.Contain("Main street");
        message.Should().NotContain("Test\n Cafe");
        body.RootElement.TryGetProperty("reply_markup", out _).Should().BeFalse();
    }

    [Fact]
    public async Task SendAsync_RelayReceivesTokenOnlyInAuthorizationHeader()
    {
        const string token = "123456:fake-test-token";
        const string relayUrl = "https://relay.example/telegram/sendMessage";
        var handler = new ReplyHandler(HttpStatusCode.OK, "{\"ok\":true,\"result\":{\"message_id\":43,\"chat\":{\"id\":-123}}}");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.telegram.org/") };
        var client = CreateClient(http, new TelegramModerationOptions
        {
            BotToken = token, ChatId = "-123", RelayUrl = relayUrl
        });
        var id = Guid.NewGuid();

        await client.SendAsync(new ModerationSubmissionCreated(ModerationSubmissionKind.Shop, id, null),
            TestContext.Current.CancellationToken);

        handler.Url.Should().Be(relayUrl).And.NotContain(token);
        handler.Authorization.Should().Be($"Bearer {token}");
        handler.Method.Should().Be(HttpMethod.Post);
        using var body = JsonDocument.Parse(handler.Body!);
        body.RootElement.GetProperty("chat_id").GetString().Should().Be("-123");
        body.RootElement.GetProperty("text").GetString().Should().Contain(id.ToString());
        handler.Body.Should().NotContain(token);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "{\"ok\":false,\"description\":\"rejected\"}", false)]
    [InlineData(HttpStatusCode.BadRequest, "{\"ok\":false,\"description\":\"Bad Request: chat not found\"}", false)]
    [InlineData(HttpStatusCode.Forbidden, "{\"ok\":false}", false)]
    [InlineData(HttpStatusCode.TooManyRequests, "{\"ok\":false}", false)]
    [InlineData(HttpStatusCode.BadGateway, "unavailable", false)]
    [InlineData(HttpStatusCode.OK, "{\"ok\":false}", true)]
    [InlineData(HttpStatusCode.Unauthorized, "unauthorized", true)]
    [InlineData(HttpStatusCode.TooManyRequests, "{\"ok\":false}", true)]
    [InlineData(HttpStatusCode.BadGateway, "unavailable", true)]
    [InlineData(HttpStatusCode.TemporaryRedirect, "redirect", true)]
    public async Task SendAsync_UnsuccessfulTelegramReplyThrows(HttpStatusCode status, string response,
        bool useRelay)
    {
        var handler = new ReplyHandler(status, response);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.telegram.org/") };
        var client = CreateClient(http, new TelegramModerationOptions
            {
                BotToken = "test-token", ChatId = "123",
                RelayUrl = useRelay ? "https://relay.example/telegram/sendMessage" : ""
            });

        var send = () => client.SendAsync(new ModerationSubmissionCreated(ModerationSubmissionKind.Shop,
            Guid.NewGuid(), Guid.NewGuid()), TestContext.Current.CancellationToken);

        var error = await send.Should().ThrowAsync<HttpRequestException>();
        error.Which.ToString().Should().NotContain("test-token");
        error.Which.StatusCode.Should().Be(status);
    }

    [Fact]
    public async Task SendAsync_BadRequestIncludesSanitizedTelegramReason()
    {
        const string token = "123456:fake-test-token";
        var description = $"Bad Request: {token}\r\nchat not found";
        var handler = new ReplyHandler(HttpStatusCode.BadRequest,
            JsonSerializer.Serialize(new { ok = false, error_code = 400, description }));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.telegram.org/") };
        var client = CreateClient(http, new TelegramModerationOptions { BotToken = token, ChatId = "123" });

        var send = () => client.SendAsync(new ModerationSubmissionCreated(ModerationSubmissionKind.Shop,
            Guid.NewGuid(), Guid.NewGuid()), TestContext.Current.CancellationToken);

        var error = await send.Should().ThrowAsync<HttpRequestException>();
        error.Which.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        error.Which.Message.Should().Contain("Bad Request:").And.Contain("chat not found")
            .And.Contain("[redacted]").And.NotContain(token).And.NotContain("\r").And.NotContain("\n");
    }

    [Fact]
    public async Task SendAsync_NonJsonRelayErrorKeepsStatusWithoutBody()
    {
        var handler = new ReplyHandler(HttpStatusCode.BadRequest, "<html>private diagnostic</html>");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.telegram.org/") };
        var client = CreateClient(http, new TelegramModerationOptions
        {
            BotToken = "test-token", ChatId = "123", RelayUrl = "https://relay.example/telegram/sendMessage"
        });

        var send = () => client.SendAsync(new ModerationSubmissionCreated(ModerationSubmissionKind.Shop,
            Guid.NewGuid(), Guid.NewGuid()), TestContext.Current.CancellationToken);

        var error = await send.Should().ThrowAsync<HttpRequestException>();
        error.Which.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        error.Which.Message.Should().NotContain("private diagnostic").And.NotContain("test-token");
    }

    private static TelegramModerationClient CreateClient(HttpClient http, TelegramModerationOptions settings) =>
        new(http, Options.Create(settings), new StubModerationReviewRepository(),
            new TelegramCheckInPhotoClient(new HttpClient(), Options.Create(new GatewayAuthOptions())));

    [Fact]
    public async Task ConfirmedDeliveryRecordsSubmissionAndTelegramMessageIdWithoutToken()
    {
        var handler = new ReplyHandler(HttpStatusCode.OK,
            "{\"ok\":true,\"result\":{\"message_id\":42,\"chat\":{\"id\":123}}}");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.telegram.org/") };
        var logger = new RecordingLogger();
        var client = new TelegramModerationClient(http,
            Options.Create(new TelegramModerationOptions { BotToken = "test-token", ChatId = "123" }),
            new StubModerationReviewRepository(),
            new TelegramCheckInPhotoClient(new HttpClient(), Options.Create(new GatewayAuthOptions())), logger);
        var id = Guid.NewGuid();
        await client.SendAsync(new ModerationSubmissionCreated(ModerationSubmissionKind.Shop, id, null),
            TestContext.Current.CancellationToken);
        Assert.Contains(logger.Messages, m => m.Contains(id.ToString()) && m.Contains("delivered: message 42"));
        Assert.All(logger.Messages, m => Assert.DoesNotContain("test-token", m));
    }

    private sealed class RecordingLogger : ILogger<TelegramModerationClient>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }

    [Theory]
    [InlineData("{\"ok\":true}")]
    [InlineData("{\"ok\":true,\"result\":{\"message_id\":1,\"chat\":{\"id\":999}}}")]
    [InlineData("{\"ok\":true,\"result\":{\"message_id\":0,\"chat\":{\"id\":123}}}")]
    public async Task MissingOrWrongChatReceipt_IsNotTreatedAsDelivered(string response)
    {
        var handler = new ReplyHandler(HttpStatusCode.OK, response);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.telegram.org/") };
        var client = CreateClient(http, new TelegramModerationOptions { BotToken = "test-token", ChatId = "123" });
        await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync(
            new ModerationSubmissionCreated(ModerationSubmissionKind.Shop, Guid.NewGuid(), null),
            TestContext.Current.CancellationToken));
    }

    private sealed class ReplyHandler(HttpStatusCode status, string content) : HttpMessageHandler
    {
        public string? Url { get; private set; }
        public string? Body { get; private set; }
        public string? Authorization { get; private set; }
        public HttpMethod? Method { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Url = request.RequestUri?.AbsoluteUri;
            Authorization = request.Headers.Authorization?.ToString();
            Method = request.Method;
            Body = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(content) };
        }
    }
}
