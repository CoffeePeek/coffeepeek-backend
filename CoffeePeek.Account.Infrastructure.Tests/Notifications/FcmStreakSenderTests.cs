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
    [InlineData("ru", 1, "1 день подряд", "2-й день")]
    [InlineData("ru", 2, "2 дня подряд", "3-й день")]
    [InlineData("ru", 5, "5 дней подряд", "6-й день")]
    [InlineData("ru", 11, "11 дней подряд", "12-й день")]
    [InlineData("ru", 14, "14 дней подряд", "15-й день")]
    [InlineData("ru", 21, "21 день подряд", "22-й день")]
    [InlineData("ru", 22, "22 дня подряд", "23-й день")]
    [InlineData("ru", 111, "111 дней подряд", "112-й день")]
    [InlineData("be", 1, "1 дзень запар", "дзень №2")]
    [InlineData("be", 2, "2 дні запар", "дзень №3")]
    [InlineData("be", 5, "5 дзён запар", "дзень №6")]
    [InlineData("be", 11, "11 дзён запар", "дзень №12")]
    [InlineData("be", 14, "14 дзён запар", "дзень №15")]
    [InlineData("be", 21, "21 дзень запар", "дзень №22")]
    [InlineData("be", 22, "22 дні запар", "дзень №23")]
    [InlineData("be", 111, "111 дзён запар", "дзень №112")]
    [InlineData("en", 1, "1 day in a row", "day 2")]
    [InlineData("en", 2, "2 days in a row", "day 3")]
    [InlineData("en", 21, "21 days in a row", "day 22")]
    [InlineData("fr", 7, "7 days in a row", "day 8")]
    public async Task ReminderUsesActualStreakAndNextDayWithLocalizedGrammar(string language, int days,
        string length, string nextDay)
    {
        var ct = TestContext.Current.CancellationToken;
        var handler = new Capture();
        var sender = Sender(handler);
        var device = Device("android", language);
        var state = State(days);

        await sender.SendAsync(device, StreakStage.Morning, state, ct);
        await sender.SendAsync(device, StreakStage.LastHour, state, ct);

        using var morning = JsonDocument.Parse(handler.Bodies[0]);
        var data = morning.RootElement.GetProperty("message").GetProperty("data");
        Assert.Contains(length, data.GetProperty("body").GetString());
        Assert.Contains(nextDay, data.GetProperty("body").GetString());
        Assert.Equal(days.ToString(System.Globalization.CultureInfo.InvariantCulture), data.GetProperty("days").GetString());
        using var lastHour = JsonDocument.Parse(handler.Bodies[1]);
        Assert.Contains(length, lastHour.RootElement.GetProperty("message").GetProperty("data").GetProperty("title").GetString());
    }

    [Theory]
    [InlineData("android", "ru")]
    [InlineData("android", "be")]
    [InlineData("android", "en")]
    [InlineData("ios", "ru")]
    [InlineData("ios", "be")]
    [InlineData("ios", "en")]
    public async Task EachReminderStageHasDistinctTitleAndBody(string platform, string language)
    {
        var ct = TestContext.Current.CancellationToken;
        var handler = new Capture();
        var sender = Sender(handler);
        var titles = new HashSet<string>();
        var bodies = new HashSet<string>();

        foreach (var stage in new[] { StreakStage.Morning, StreakStage.Evening, StreakStage.LastHour, StreakStage.LastMinutes })
        {
            var result = await sender.SendAsync(Device(platform, language), stage, State(7), ct);
            Assert.True(result.Accepted);
            using var json = JsonDocument.Parse(handler.Bodies[^1]);
            var message = json.RootElement.GetProperty("message");
            var copy = platform == "android" ? message.GetProperty("data")
                : message.GetProperty("apns").GetProperty("payload").GetProperty("aps").GetProperty("alert");
            var title = copy.GetProperty("title").GetString()!;
            var body = copy.GetProperty("body").GetString()!;
            Assert.True(titles.Add(title));
            Assert.True(bodies.Add(body));
            Assert.InRange(title.Length, 1, 120);
            Assert.InRange(body.Length, 1, 500);
        }
    }

    [Theory]
    [InlineData("ru")]
    [InlineData("be")]
    [InlineData("en")]
    public async Task ActivityStartUsesSameLocalizedReminderAsAndroid(string language)
    {
        var ct = TestContext.Current.CancellationToken;
        var handler = new Capture();
        var sender = Sender(handler);
        var state = State(21);
        await sender.SendAsync(Device("android", language), StreakStage.LastHour, state, ct);
        var result = await sender.SendAsync(Device("ios", language) with { PushToStartToken = "abcdef" },
            StreakStage.LastHour, state, ct);

        Assert.True(result.StartedActivity);
        using var android = JsonDocument.Parse(handler.Bodies[0]);
        using var ios = JsonDocument.Parse(handler.Bodies[1]);
        var data = android.RootElement.GetProperty("message").GetProperty("data");
        var aps = ios.RootElement.GetProperty("message").GetProperty("apns").GetProperty("payload").GetProperty("aps");
        Assert.Equal(data.GetProperty("title").GetString(), aps.GetProperty("alert").GetProperty("title").GetString());
        Assert.Equal(data.GetProperty("body").GetString(), aps.GetProperty("alert").GetProperty("body").GetString());
        Assert.Equal(21, aps.GetProperty("content-state").GetProperty("days").GetInt32());
        Assert.Equal(language, aps.GetProperty("content-state").GetProperty("language").GetString());
    }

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
