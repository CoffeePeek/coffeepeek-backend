using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Contract.Dtos.CheckIns;
using System.Globalization;

namespace CoffeePeek.Account.Infrastructure.Notifications;

internal static class StreakPushPayload
{
    internal static object Build(StreakDueDevice device, StreakStage stage, CheckInStreakDto state, long now, bool forceAlert = false)
    {
        var title = Title(stage, state.Days, device.Language);
        var body = Body(stage, state.Days, device.Language);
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

    private static string Title(StreakStage stage, int days, string language) => (stage, language) switch
    {
        (StreakStage.Morning, "ru") => "У твоей серии большие планы ☕",
        (StreakStage.Morning, "be") => "У тваёй серыі вялікія планы ☕",
        (StreakStage.Morning, _) => "Your streak has big plans ☕",
        (StreakStage.Evening, "ru") => "Кофе сегодня был? 👀",
        (StreakStage.Evening, "be") => "Сёння ўжо была кава? 👀",
        (StreakStage.Evening, _) => "Had coffee today? 👀",
        (StreakStage.LastHour, "ru") => $"{Length(days, language)}. Продолжим? 🔥",
        (StreakStage.LastHour, "be") => $"{Length(days, language)}. Працягнем? 🔥",
        (StreakStage.LastHour, _) => $"{Length(days, language)}. Keep it going? 🔥",
        (StreakStage.LastMinutes, "ru") => "Огонёк ещё можно спасти 🔥",
        (StreakStage.LastMinutes, "be") => "Агеньчык яшчэ можна выратаваць 🔥",
        (StreakStage.LastMinutes, _) => "There's still time to save your flame 🔥",
        _ => Length(days, language)
    };

    private static string Length(int days, string language)
    {
        var one = days % 10 == 1 && days % 100 != 11;
        var few = days % 10 is >= 2 and <= 4 && days % 100 is not (>= 12 and <= 14);
        var count = days.ToString(CultureInfo.InvariantCulture);
        return language switch
        {
            "ru" => $"{count} {(one ? "день" : few ? "дня" : "дней")} подряд",
            "be" => $"{count} {(one ? "дзень" : few ? "дні" : "дзён")} запар",
            _ => $"{count} {(days == 1 ? "day" : "days")} in a row"
        };
    }

    private static string Body(StreakStage stage, int days, string language) => (stage, language) switch
    {
        (StreakStage.Morning, "ru") => $"Уже {Length(days, language)}! Сегодняшняя чашка — повод начать {NextDay(days)}-й день. Добавь чекин.",
        (StreakStage.Morning, "be") => $"Ужо {Length(days, language)}! Сённяшні кубак — нагода пачаць дзень №{NextDay(days)}. Дадай чэк-ін.",
        (StreakStage.Morning, _) => $"{Length(days, language)}! Today's cup is your chance to start day {NextDay(days)}. Add a check-in.",
        (StreakStage.Evening, "ru") => "Осталось добавить его в историю. До продолжения твоей серии — один чекин.",
        (StreakStage.Evening, "be") => "Засталося дадаць яе ў гісторыю. Каб працягнуць серыю, патрэбны адзін чэк-ін.",
        (StreakStage.Evening, _) => "Add it to your story. You're one check-in away from keeping your streak going.",
        (StreakStage.LastHour, "ru") => "Полночь всё ближе. Добавь сегодняшний чекин, чтобы огонёк горел и завтра.",
        (StreakStage.LastHour, "be") => "Поўнач усё бліжэй. Дадай сённяшні чэк-ін, каб агеньчык гарэў і заўтра.",
        (StreakStage.LastHour, _) => "Midnight is getting closer. Add today's check-in to keep your flame burning tomorrow.",
        (StreakStage.LastMinutes, "ru") => "Последние минуты до полуночи. Успей добавить чекин и сохранить серию!",
        (StreakStage.LastMinutes, "be") => "Апошнія хвіліны да поўначы. Паспей дадаць чэк-ін і захаваць серыю!",
        (StreakStage.LastMinutes, _) => "Just minutes until midnight. Add a check-in before the day ends to save your streak!",
        (_, "ru") => "До полуночи",
        (_, "be") => "Да поўначы",
        _ => "Until midnight"
    };

    private static string NextDay(int days) => ((long)days + 1).ToString(CultureInfo.InvariantCulture);
}
