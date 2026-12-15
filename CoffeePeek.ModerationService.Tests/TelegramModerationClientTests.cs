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
    [InlineData(true)]
    [InlineData(false)]
    public async Task SupportNotice_OnlySendsStaticTextToPrivateModerator(bool relay)
    {
        var handler = new ReplyHandler(HttpStatusCode.OK, PrivateReceipt);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.telegram.org/") };
        var client = CreateClient(http, new TelegramModerationOptions
        {
            BotToken = "test-token", ChatId = "123", ModeratorUserId = Guid.NewGuid(), MiniAppPath = "/telegram",
            RelayUrl = relay ? "https://relay.example/telegram/sendMessage" : ""
        });
        var notice = new ModerationSubmissionCreated(ModerationSubmissionKind.SupportRequest, Guid.NewGuid(),
            Guid.NewGuid(), "sender@example.com", Guid.NewGuid(), "private text");
        await ModerationSubmissionCreatedHandler.Handle(notice, client, TestContext.Current.CancellationToken);

        handler.Count.Should().Be(1);
        handler.Url.Should().Be(relay ? "https://relay.example/telegram/sendMessage" :
            "https://api.telegram.org/bottest-token/sendMessage");
        using var json = JsonDocument.Parse(handler.Body!);
        json.RootElement.EnumerateObject().Select(x => x.Name).Should().BeEquivalentTo("chat_id", "text");
        json.RootElement.GetProperty("chat_id").GetString().Should().Be("123");
        json.RootElement.GetProperty("text").GetString().Should()
            .Be("Новое обращение в поддержку CoffeePeek. Проверьте почту поддержки.");
    }

    [Theory]
    [InlineData("-100123", true)]
    [InlineData("@channel", true)]
    [InlineData("0", true)]
    [InlineData("", true)]
    [InlineData("123", false)]
    public async Task SupportNotice_SkipsOtherDestinations(string chat, bool mapped)
    {
        var handler = new ReplyHandler(HttpStatusCode.OK, PrivateReceipt);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.telegram.org/") };
        var client = CreateClient(http, new TelegramModerationOptions
        {
            BotToken = "test-token", ChatId = chat, ModeratorUserId = mapped ? Guid.NewGuid() : Guid.Empty
        });
        await client.SendAsync(new ModerationSubmissionCreated(ModerationSubmissionKind.SupportRequest,
            Guid.NewGuid(), null), TestContext.Current.CancellationToken);
        handler.Count.Should().Be(0);
    }

    [Fact]
    public async Task SupportNotice_DoesNotAcceptAnotherChatsReceipt()
    {
        var handler = new ReplyHandler(HttpStatusCode.OK, PrivateReceipt);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.telegram.org/") };
        var client = CreateClient(http, new TelegramModerationOptions
            { BotToken = "test-token", ChatId = "456", ModeratorUserId = Guid.NewGuid() });
        var send = () => client.SendAsync(new ModerationSubmissionCreated(ModerationSubmissionKind.SupportRequest,
            Guid.NewGuid(), null), TestContext.Current.CancellationToken);
        await send.Should().ThrowAsync<HttpRequestException>();
    }

    [Theory]
    [InlineData("123456:fake-test-token")]
    [InlineData("test-token")]
    public async Task SendAsync_GroupOmitsUnpublishedContentAndUsesAdminLink(string token)
    {
        var handler = new ReplyHandler(HttpStatusCode.OK, "{\"ok\":true,\"result\":{\"message_id\":42,\"chat\":{\"id\":-123}}}");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.telegram.org/") };
        var client = CreateClient(http, new TelegramModerationOptions { BotToken = token, ChatId = "-123", MiniAppPath = "/telegram" });
        var id = Guid.NewGuid();

        await client.SendAsync(new ModerationSubmissionCreated(ModerationSubmissionKind.Shop, id, null,
            "  Test\n Cafe ", Details: "Main street"), TestContext.Current.CancellationToken);

        handler.Url.Should().Be($"https://api.telegram.org/bot{token}/sendMessage");
        handler.Authorization.Should().BeNull();
        using var body = JsonDocument.Parse(handler.Body!);
        body.RootElement.GetProperty("chat_id").GetString().Should().Be("-123");
        var message = body.RootElement.GetProperty("text").GetString();
        message.Should().Be("Новая кофейня");
        var button = body.RootElement.GetProperty("reply_markup").GetProperty("inline_keyboard")[0][0];
        button.GetProperty("url").GetString().Should().Be($"https://platform-admin.coffeepeek.by/shops/{id:D}");
        button.TryGetProperty("web_app", out _).Should().BeFalse();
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
        body.RootElement.GetProperty("text").GetString().Should().NotContain(id.ToString());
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

    [Theory]
    [InlineData("Menu", "Меню", true)]
    [InlineData("Roasters", "Обжарщики", false)]
    [InlineData("CoffeeShelf", "Кофейная полка", true)]
    [InlineData("FutureSection", "Правки карточки", false)]
    public async Task NotificationHandler_UsesPublishedNameAndRoutesToTheRequest(string section, string label,
        bool miniApp)
    {
        var shopId = Guid.NewGuid();
        var user = Guid.NewGuid();
        var id = Guid.NewGuid();
        var shops = new ReplyHandler(HttpStatusCode.OK, JsonSerializer.Serialize(new { id = shopId, name = "Кофеёк" }));
        using var shopHttp = new HttpClient(shops) { BaseAddress = new Uri("http://shops/") };
        var handler = new ReplyHandler(HttpStatusCode.OK, PrivateReceipt);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.telegram.org/") };
        var client = new TelegramModerationClient(http, Options.Create(new TelegramModerationOptions
            {
                BotToken = "test-token", ChatId = "123", MiniAppPath = miniApp ? "/telegram" : "",
                AdminBaseUrl = "https://admin.test/"
            }), new StubModerationReviewRepository(), new TelegramCheckInPhotoClient(new HttpClient(),
                Options.Create(new GatewayAuthOptions())), shopNames: new TelegramShopNameClient(shopHttp,
                Options.Create(new GatewayAuthOptions { SecretKey = "gateway-test" })));

        await ModerationSubmissionCreatedHandler.Handle(new ModerationSubmissionCreated(
            ModerationSubmissionKind.ShopChange, id, user, section, shopId, "Позиций: 3"), client,
            TestContext.Current.CancellationToken);

        Assert.Equal($"http://shops/internal/shops/{shopId:D}/name", shops.Url);
        Assert.Equal("gateway-test", shops.GatewayAuth);
        Assert.Null(shops.Authorization);
        Assert.Null(handler.GatewayAuth);
        using var json = JsonDocument.Parse(handler.Body!);
        var message = json.RootElement;
        Assert.Equal($"Изменение кофейни · Кофеёк\n{label}\nПозиций: 3", message.GetProperty("text").GetString());
        var button = message.GetProperty("reply_markup").GetProperty("inline_keyboard")[0][0];
        Assert.False(button.TryGetProperty("callback_data", out _));
        Assert.Equal(miniApp, button.TryGetProperty("web_app", out var app));
        if (miniApp)
        {
            Assert.Equal($"https://admin.test/telegram?request={id:D}", app.GetProperty("url").GetString());
            Assert.False(button.TryGetProperty("url", out _));
        }
        else Assert.Equal($"https://admin.test/shop-change-requests/{id:D}", button.GetProperty("url").GetString());
        Assert.DoesNotContain(shopId.ToString(), handler.Body);
        Assert.DoesNotContain(user.ToString(), handler.Body);
    }

    private const string PrivateReceipt = """{"ok":true,"result":{"message_id":42,"chat":{"id":123}}}""";

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "")]
    [InlineData(HttpStatusCode.OK, "invalid")]
    [InlineData(HttpStatusCode.OK, "{\"name\":\"wrong shop\"}")]
    public async Task MissingShop_StillDeliversLegacyEvent(HttpStatusCode status, string result)
    {
        var shops = new ReplyHandler(status, result);
        using var shopHttp = new HttpClient(shops) { BaseAddress = new Uri("http://shops/") };
        var telegram = new ReplyHandler(HttpStatusCode.OK, PrivateReceipt);
        using var http = new HttpClient(telegram) { BaseAddress = new Uri("https://api.telegram.org/") };
        var client = new TelegramModerationClient(http, Options.Create(new TelegramModerationOptions
            { BotToken = "test-token", ChatId = "123" }), new StubModerationReviewRepository(),
            new TelegramCheckInPhotoClient(new HttpClient(), Options.Create(new GatewayAuthOptions())),
            shopNames: new TelegramShopNameClient(shopHttp, Options.Create(new GatewayAuthOptions { SecretKey = "test" })));
        await client.SendAsync(new ModerationSubmissionCreated(ModerationSubmissionKind.ShopChange,
            Guid.NewGuid(), Guid.NewGuid(), "Roasters", Guid.NewGuid()), TestContext.Current.CancellationToken);
        using var json = JsonDocument.Parse(telegram.Body!);
        Assert.Equal("Изменение кофейни\nОбжарщики", json.RootElement.GetProperty("text").GetString());
    }

    [Fact]
    public async Task GroupCheckIn_DoesNotLoadPrivateContentOrOfferDecisions()
    {
        var telegram = new ReplyHandler(HttpStatusCode.OK,
            """{"ok":true,"result":{"message_id":42,"chat":{"id":-123}}}""");
        using var http = new HttpClient(telegram) { BaseAddress = new Uri("https://api.telegram.org/") };
        var client = CreateClient(http, new TelegramModerationOptions
        {
            BotToken = "test-token", ChatId = "-123", ModeratorUserId = Guid.NewGuid(), MiniAppPath = "/telegram"
        });
        await client.SendAsync(new ModerationSubmissionCreated(ModerationSubmissionKind.CheckIn,
            Guid.NewGuid(), Guid.NewGuid(), "alice", Guid.NewGuid(), "private"), TestContext.Current.CancellationToken);
        using var json = JsonDocument.Parse(telegram.Body!);
        Assert.Equal("Чек-ин", json.RootElement.GetProperty("text").GetString());
        Assert.DoesNotContain("private", telegram.Body);
        Assert.DoesNotContain("callback_data", telegram.Body);
        Assert.DoesNotContain("web_app", telegram.Body);
        Assert.Contains("/check-ins", telegram.Body);
    }

    [Theory]
    [InlineData(ModerationSubmissionKind.Shop, "shop=")]
    [InlineData(ModerationSubmissionKind.Roaster, "roaster=")]
    [InlineData(ModerationSubmissionKind.ShopIssue, "queue=shop-reports")]
    [InlineData(ModerationSubmissionKind.CheckInReport, "queue=check-in-reports")]
    public async Task PrivateChat_LaunchUsesOnlyTypedRoutingData(ModerationSubmissionKind kind, string target)
    {
        var telegram = new ReplyHandler(HttpStatusCode.OK, PrivateReceipt);
        using var http = new HttpClient(telegram) { BaseAddress = new Uri("https://api.telegram.org/") };
        var client = CreateClient(http, new TelegramModerationOptions
        {
            BotToken = "test-token", ChatId = "123", MiniAppPath = "/telegram"
        });
        var requestId = Guid.NewGuid();
        await client.SendAsync(new ModerationSubmissionCreated(kind, requestId, Guid.NewGuid(),
            " Test\n Cafe ", Guid.NewGuid(), "https://example.test/?request=untrusted"), TestContext.Current.CancellationToken);

        using var json = JsonDocument.Parse(telegram.Body!);
        var body = json.RootElement;
        var app = body.GetProperty("reply_markup").GetProperty("inline_keyboard")[0][0].GetProperty("web_app");
        if (target.EndsWith('='))
        {
            target += requestId.ToString("D");
            Assert.Contains("Test Cafe", body.GetProperty("text").GetString());
        }
        Assert.Equal($"https://platform-admin.coffeepeek.by/telegram?{target}", app.GetProperty("url").GetString());
        Assert.True(body.GetProperty("link_preview_options").GetProperty("is_disabled").GetBoolean());
    }

    private sealed class ReplyHandler(HttpStatusCode status, string content) : HttpMessageHandler
    {
        public int Count { get; private set; }
        public string? Url { get; private set; }
        public string? Body { get; private set; }
        public string? Authorization { get; private set; }
        public string? GatewayAuth { get; private set; }
        public HttpMethod? Method { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Count++;
            Url = request.RequestUri?.AbsoluteUri;
            Authorization = request.Headers.Authorization?.ToString();
            GatewayAuth = request.Headers.TryGetValues("X-Gateway-Auth", out var auth) ? auth.Single() : null;
            Method = request.Method;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(content) };
        }
    }
}
