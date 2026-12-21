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

    private sealed class Capture : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
