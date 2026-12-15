using System.Net;
using System.Text.Json;
using CoffeePeek.Contract.Events.Moderation;
using CoffeePeek.Moderation.Domain.Aggregates.ModerationReviewAggregate;
using CoffeePeek.Moderation.Domain.Entities;
using CoffeePeek.Moderation.Infrastructure.Notifications;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.Extensions.Options;
using OpenTelemetry;

namespace CoffeePeek.ModerationService.Tests;

public class TelegramCheckInNotificationTests
{
    [Fact]
    public async Task PendingCheckIn_SendsTextLinksButtonsAndPrivatePhoto()
    {
        var userId = Guid.NewGuid();
        var photoId = Guid.NewGuid();
        var photo = PhotoMetadata.CreateCheckInPhoto(photoId, 0, "latte.png", "image/png", "private/latte.png", 3, userId);
        var review = ModerationReview.CreateCheckInSnapshot(Guid.NewGuid(), 1, userId, Guid.NewGuid(),
            "alice", "Вкусный латте", null, null, null, null, DateTime.UtcNow, [photo]);
        var repository = new StubModerationReviewRepository(review);
        var telegramHandler = new CapturingHandler();
        var mediaHandler = new CapturingHandler();
        using var telegramHttp = new HttpClient(telegramHandler) { BaseAddress = new Uri("https://api.telegram.org/") };
        using var mediaHttp = new HttpClient(mediaHandler) { BaseAddress = new Uri("http://media/") };
        var client = new TelegramModerationClient(telegramHttp, Options.Create(new TelegramModerationOptions
        {
            BotToken = "test-token", ChatId = "123", RelayUrl = "https://relay.test/telegram/sendMessage",
            ModeratorUserId = Guid.NewGuid()
        }), repository, new TelegramCheckInPhotoClient(mediaHttp,
            Options.Create(new GatewayAuthOptions { SecretKey = "gateway-test" })));

        await client.SendAsync(new ModerationSubmissionCreated(ModerationSubmissionKind.CheckIn, review.Id,
            userId, "alice", review.ShopId, review.Comment), TestContext.Current.CancellationToken);

        Assert.Equal(2, telegramHandler.Requests.Count);
        Assert.All(telegramHandler.InstrumentationSuppressed, Assert.True);
        Assert.False(Sdk.SuppressInstrumentation);
        using var message = JsonDocument.Parse(telegramHandler.Requests[0].Body);
        var body = message.RootElement;
        Assert.Contains("Вкусный латте", body.GetProperty("text").GetString());
        Assert.DoesNotContain(review.Id.ToString(), body.GetProperty("text").GetString());
        Assert.DoesNotContain(userId.ToString(), body.GetProperty("text").GetString());
        var buttons = body.GetProperty("reply_markup").GetProperty("inline_keyboard")[0];
        Assert.Equal($"a:{review.Id:N}", buttons[0].GetProperty("callback_data").GetString());
        Assert.Equal($"r:{review.Id:N}", buttons[1].GetProperty("callback_data").GetString());
        Assert.EndsWith("/telegram/sendPhoto", telegramHandler.Requests[1].Url);
        Assert.Contains("latte.png", telegramHandler.Requests[1].Body);
        Assert.Single(mediaHandler.Requests);
        Assert.EndsWith($"/internal/check-in-photos/{review.CheckInId}/{photoId}", mediaHandler.Requests[0].Url);
        Assert.Equal("gateway-test", mediaHandler.Requests[0].GatewayAuth);
        Assert.Equal(userId.ToString(), mediaHandler.Requests[0].UserId);
    }

    [Fact]
    public async Task AutoApprovedEmptyCheckIn_HasNoDecisionButtons()
    {
        var userId = Guid.NewGuid();
        var review = ModerationReview.CreateCheckInSnapshot(Guid.NewGuid(), 1, userId, Guid.NewGuid(),
            "alice", "", null, null, null, null, DateTime.UtcNow, []);
        var repository = new StubModerationReviewRepository(review);
        var handler = new CapturingHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.telegram.org/") };
        var client = new TelegramModerationClient(http, Options.Create(new TelegramModerationOptions
        {
            BotToken = "test-token", ChatId = "123", ModeratorUserId = Guid.NewGuid()
        }), repository, new TelegramCheckInPhotoClient(new HttpClient(),
            Options.Create(new GatewayAuthOptions())));

        await client.SendAsync(new ModerationSubmissionCreated(ModerationSubmissionKind.CheckIn, review.Id, userId),
            TestContext.Current.CancellationToken);

        using var message = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        Assert.True(Assert.Single(handler.InstrumentationSuppressed));
        Assert.False(Sdk.SuppressInstrumentation);
        var row = Assert.Single(message.RootElement.GetProperty("reply_markup").GetProperty("inline_keyboard").EnumerateArray());
        var button = Assert.Single(row.EnumerateArray());
        Assert.False(button.TryGetProperty("callback_data", out _));
        Assert.EndsWith("/check-ins", button.GetProperty("url").GetString());
        Assert.Contains("Текст: нет", message.RootElement.GetProperty("text").GetString());
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public List<(string Url, string Body, string? GatewayAuth, string? UserId)> Requests { get; } = [];
        public List<bool> InstrumentationSuppressed { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            InstrumentationSuppressed.Add(Sdk.SuppressInstrumentation);
            Requests.Add((request.RequestUri!.ToString(), request.Content is null
                    ? "" : await request.Content.ReadAsStringAsync(ct),
                request.Headers.TryGetValues("X-Gateway-Auth", out var auth) ? auth.Single() : null,
                request.Headers.TryGetValues("X-User-Id", out var user) ? user.Single() : null));
            return request.RequestUri.Host == "media"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) }
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"ok\":true,\"result\":{\"message_id\":42,\"chat\":{\"id\":123}}}")
                };
        }
    }
}
