using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Contract.Dtos.CheckIns;
using System.Globalization;

namespace CoffeePeek.Account.Infrastructure.Notifications;

internal static class StreakPushPayload
{
    internal static object Build(StreakDueDevice device, StreakStage stage, CheckInStreakDto state, long now, bool forceAlert = false)
    {
        var title = Title(state.Days, device.Language);
        var body = Body(stage, device.Language);
        var data = new Dictionary<string, string>
        {
            ["type"] = "check_in_streak", ["userId"] = device.UserId.ToString(),
            ["day"] = stage == StreakStage.Cancel ? device.LastDay ?? state.LocalDate : state.LocalDate, ["days"] = state.Days.ToString(CultureInfo.InvariantCulture),
            ["deadline"] = state.DeadlineUnixSeconds.ToString(CultureInfo.InvariantCulture),
            ["stage"] = ((int)stage).ToString(CultureInfo.InvariantCulture),
            ["title"] = title, ["body"] = body
        };
        var ttl = Math.Clamp(state.DeadlineUnixSeconds - now, 0, 86400);
        if (device.Platform == "android")
            return new { message = new { token = device.Token, data, android = new { priority = "HIGH", ttl = $"{(stage == StreakStage.Cancel ? 300 : ttl)}s" } } };
        if (!forceAlert && ActivityEvent(device, stage, state.LocalDate) is { } action)
            return Activity(device, stage, state, now, action, title, body);
        var headers = new Dictionary<string, string> { ["apns-collapse-id"] = $"streak-{state.LocalDate}",
            ["apns-expiration"] = (stage == StreakStage.Cancel ? now + 300 : state.DeadlineUnixSeconds).ToString(CultureInfo.InvariantCulture) };
        if (stage == StreakStage.Cancel)
        {
            headers["apns-push-type"] = "background"; headers["apns-priority"] = "5";
            return new { message = new { token = device.Token, data, apns = new { headers, payload = new { aps = new Dictionary<string, object> { ["content-available"] = 1 } } } } };
        }
        headers["apns-push-type"] = "alert"; headers["apns-priority"] = "10";
        return new { message = new { token = device.Token, data, apns = new { headers, payload = new { aps = new Dictionary<string, object> {
            ["alert"] = new { title, body }, ["category"] = "CHECK_IN_STREAK", ["mutable-content"] = 1, ["sound"] = "default", ["thread-id"] = "check-in-streak"
        } } } } };
    }

    internal static string? ActivityEvent(StreakDueDevice device, StreakStage stage, string date)
    {
        if (device.Platform != "ios" || stage == StreakStage.Morning) return null;
        if (stage == StreakStage.Cancel) return device.ActivityToken is not null ? "end" : null;
        if (device.ActivityToken is not null && device.ActivityDate == date) return "update";
        return device.StartedActivityDay != date && device.PushToStartToken is not null ? "start" : null;
    }

    private static object Activity(StreakDueDevice device, StreakStage stage, CheckInStreakDto state, long now,
        string action, string title, string body)
    {
        var day = action == "end" ? device.ActivityDate ?? state.LocalDate : state.LocalDate;
        var aps = new Dictionary<string, object>
        {
            ["timestamp"] = now, ["event"] = action, ["stale-date"] = state.DeadlineUnixSeconds,
            ["content-state"] = new { days = state.Days, deadline = state.DeadlineUnixSeconds, stage = (int)stage, language = device.Language }
        };
        if (action == "start")
        {
            aps["attributes-type"] = "CoffeePeekStreakAttributes";
            aps["attributes"] = new { accountId = device.UserId.ToString(), day };
            aps["alert"] = new { title, body };
            aps["input-push-token"] = 1;
        }
        if (action == "end") aps["dismissal-date"] = now;
        return new { message = new { token = device.Token, apns = new Dictionary<string, object>
        {
            ["live_activity_token"] = action == "start" ? device.PushToStartToken! : device.ActivityToken!,
            ["headers"] = new Dictionary<string, string> { ["apns-priority"] = "10", ["apns-push-type"] = "liveactivity",
                ["apns-expiration"] = (action == "end" ? now + 300 : state.DeadlineUnixSeconds).ToString(CultureInfo.InvariantCulture) },
            ["payload"] = new { aps }
        } } };
    }

    internal static string Title(int days, string language)
    {
        var one = days % 10 == 1 && days % 100 != 11;
        var few = days % 10 is >= 2 and <= 4 && days % 100 is not (>= 12 and <= 14);
        return language switch
        {
            "ru" => $"{days} {(one ? "день" : few ? "дня" : "дней")} подряд",
            "be" => $"{days} {(one ? "дзень" : few ? "дні" : "дзён")} запар",
            _ => $"{days} {(days == 1 ? "day" : "days")} in a row"
        };
    }

    private static string Body(StreakStage stage, string language) => (stage, language) switch
    {
        (StreakStage.Morning, "ru") => "Чекин до полуночи",
        (StreakStage.Morning, "be") => "Чэк-ін да поўначы",
        (StreakStage.Morning, _) => "Check in before midnight",
        (_, "ru") => "До полуночи",
        (_, "be") => "Да поўначы",
        _ => "Until midnight"
    };
}
