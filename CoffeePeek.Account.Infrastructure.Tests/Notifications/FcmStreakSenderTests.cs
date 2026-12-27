using System.Net;
using System.Text.Json;
using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Account.Infrastructure.Notifications;
using CoffeePeek.Contract.Dtos.CheckIns;
using Google.Apis.Auth.OAuth2;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Account.Infrastructure.Tests.Notifications;

public sealed class FcmStreakSenderTests
{
    [Theory]
    [InlineData("android", StreakStage.Evening, null)]
    [InlineData("ios", StreakStage.Evening, "start")]
    [InlineData("ios", StreakStage.LastHour, "update")]
    [InlineData("ios", StreakStage.Cancel, "end")]
    public async Task SendsDataOnlyAndroidOrActivityKitEvent(string platform, StreakStage stage, string? action)
    {
        var ct = TestContext.Current.CancellationToken;
        var handler = new Capture();
        var sender = new FcmStreakSender(new HttpClient(handler), GoogleCredential.FromAccessToken("test-oauth-token"),
            Microsoft.Extensions.Options.Options.Create(new PushNotificationOptions { ProjectId = "test" }), TimeProvider.System);
        var day = "2026-12-21";
        var device = new StreakDueDevice(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "fcm",
            platform, "UTC", "ru", "abcdef", action is "update" or "end" ? "123456" : null,
            action is "update" or "end" ? day : null, day, StreakStage.Morning, null);
        var result = await sender.SendAsync(device, stage, new CheckInStreakDto(3, false, day, DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()), ct);
        Assert.True(result.Accepted);
        using var json = JsonDocument.Parse(handler.Bodies[0]);
        var message = json.RootElement.GetProperty("message");
        Assert.False(message.TryGetProperty("notification", out _));
        if (platform == "android")
        {
            Assert.Equal("check_in_streak", message.GetProperty("data").GetProperty("type").GetString());
            Assert.Equal("HIGH", message.GetProperty("android").GetProperty("priority").GetString());
        }
        else
        {
            var apns = message.GetProperty("apns");
            Assert.Equal(action, apns.GetProperty("payload").GetProperty("aps").GetProperty("event").GetString());
            Assert.Equal(action == "start" ? "abcdef" : "123456", apns.GetProperty("live_activity_token").GetString());
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, false)]
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]
    [InlineData(HttpStatusCode.BadRequest, false)]
    [InlineData(null, true)]
    public async Task EndedActivityIsReportedSeparatelyFromClearingTheNotification(HttpStatusCode? clearing, bool retry)
    {
        var handler = new Capture { Next = clearing };
        var result = await Sender(handler).SendAsync(Ended(), StreakStage.Cancel, State(), TestContext.Current.CancellationToken);

        Assert.Equal(new StreakSendResult(!retry, Retry: retry, EndedActivity: true), result);
        Assert.Equal(2, handler.Bodies.Count);
        // After the store forgets the activity, the retry is the notification part alone.
        handler = new Capture();
        Assert.True((await Sender(handler).SendAsync(Ended() with { ActivityToken = null, ActivityDate = null }, StreakStage.Cancel, State(),
            TestContext.Current.CancellationToken)).Accepted);
        Assert.Contains("content-available", Assert.Single(handler.Bodies));
    }

    [Fact]
    public async Task ShutdownWhileClearingIsNotReportedAsAResult()
    {
        using var stop = new CancellationTokenSource();
        var handler = new Capture { Next = null, BeforeSecond = stop.Cancel };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Sender(handler).SendAsync(Ended(), StreakStage.Cancel, State(), stop.Token));
    }

    private static FcmStreakSender Sender(HttpMessageHandler handler) => new(new HttpClient(handler), GoogleCredential.FromAccessToken("test-oauth-token"),
        Microsoft.Extensions.Options.Options.Create(new PushNotificationOptions { ProjectId = "test" }), TimeProvider.System);

    private static StreakDueDevice Ended() => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "fcm",
        "ios", "UTC", "ru", "abcdef", "123456", "2026-12-21", "2026-12-21", StreakStage.Evening, null);

    private static CheckInStreakDto State() => new(3, true, "2026-12-21", DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds());

    private sealed class Capture : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];
        /// <summary>Answer to every request after the first; null is a lost connection.</summary>
        public HttpStatusCode? Next { get; init; } = HttpStatusCode.OK;
        public Action? BeforeSecond { get; init; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(ct));
            if (Bodies.Count == 1) return new HttpResponseMessage(HttpStatusCode.OK);
            BeforeSecond?.Invoke();
            ct.ThrowIfCancellationRequested();
            return new HttpResponseMessage(Next ?? throw new HttpRequestException("connection lost"));
        }
    }
}
