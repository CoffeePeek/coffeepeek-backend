using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Contract.Dtos.CheckIns;
using Google.Apis.Auth.OAuth2;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Account.Infrastructure.Notifications;

public sealed class FcmStreakSender(HttpClient http, GoogleCredential credential, IOptions<PushNotificationOptions> options,
    TimeProvider time) : IStreakPushSender
{
    public async Task<StreakSendResult> SendAsync(StreakDueDevice device, StreakStage stage, CheckInStreakDto streak, CancellationToken ct)
    {
        var now = time.GetUtcNow().ToUnixTimeSeconds();
        var action = StreakPushPayload.ActivityEvent(device, stage, streak.LocalDate);
        if (stage != StreakStage.Cancel && now >= streak.DeadlineUnixSeconds) return new(false);
        var status = await SendPayloadAsync(StreakPushPayload.Build(device, stage, streak, now), ct);
        if (status is >= HttpStatusCode.OK and < HttpStatusCode.MultipleChoices)
        {
            return action == "end" ? await ClearNotificationAsync(StreakPushPayload.Build(device, stage, streak, now, forceAlert: true), ct)
                : new(true, action == "start");
        }
        if (action is not null && status is HttpStatusCode.BadRequest or HttpStatusCode.NotFound)
            status = await SendPayloadAsync(StreakPushPayload.Build(device, stage, streak, now, forceAlert: true), ct);
        return new(status is >= HttpStatusCode.OK and < HttpStatusCode.MultipleChoices, Retry: IsTemporary(status));
    }

    // The activity has ended by now, so a failure here must not send "end" again.
    private async Task<StreakSendResult> ClearNotificationAsync(object payload, CancellationToken ct)
    {
        bool retry;
        try { retry = IsTemporary(await SendPayloadAsync(payload, ct)); }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested) { retry = true; }
        return new(!retry, Retry: retry, EndedActivity: true);
    }

    private static bool IsTemporary(HttpStatusCode status) =>
        status is HttpStatusCode.TooManyRequests or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden || (int)status >= 500;

    private async Task<HttpStatusCode> SendPayloadAsync(object payload, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"https://fcm.googleapis.com/v1/projects/{Uri.EscapeDataString(options.Value.ProjectId)}/messages:send");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
            await credential.UnderlyingCredential.GetAccessTokenForRequestAsync(cancellationToken: ct));
        request.Content = JsonContent.Create(payload);
        using var response = await http.SendAsync(request, ct);
        return response.StatusCode;
    }
}
