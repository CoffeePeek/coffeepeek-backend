using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Account.Domain.Entities.Notifications;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Time;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace CoffeePeek.Account.Persistence.Notifications;

public sealed partial class PushNotificationStore
{
    private void ConfigureStreak(PushDevice device, StreakDeviceRegistration? registration, bool accountChanged)
    {
        if (accountChanged || registration is null && device.StreakPlatform is not null)
        {
            device.StreakLastDay = null;
            device.StreakLastStage = 0;
            device.StreakStartedActivityDay = null;
            device.StreakActivityToken = null;
            device.StreakActivityDate = null;
            device.StreakClaimId = Guid.NewGuid();
        }
        if (registration is null)
        {
            device.StreakPlatform = null; device.StreakNextAtUtc = null; device.StreakStartToken = null;
            device.StreakTimeZone = null; device.StreakLanguage = null;
            return;
        }
        ValidateStreak(registration);
        var language = registration.Language.Split('-', '_')[0].ToLowerInvariant();
        var calendarChanged = device.StreakTimeZone != registration.TimeZone || device.StreakLanguage != language;
        if (calendarChanged && device.StreakLastStage != (int)StreakStage.Cancel && device.StreakLastDay ==
            CalendarClock.Date(time.GetUtcNow(), CalendarClock.Zone(registration.TimeZone)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            device.StreakLastStage = 0;
        var changed = device.StreakPlatform != registration.Platform || device.StreakTimeZone != registration.TimeZone
            || device.StreakLanguage != language || device.StreakStartToken != registration.PushToStartToken
            || (registration.ActivityToken is not null && (device.StreakActivityToken != registration.ActivityToken || device.StreakActivityDate != registration.ActivityDate));
        device.StreakPlatform = registration.Platform; device.StreakTimeZone = registration.TimeZone;
        device.StreakLanguage = language; device.StreakStartToken = registration.PushToStartToken;
        if (registration.ActivityToken is not null)
        {
            device.StreakActivityToken = registration.ActivityToken;
            device.StreakActivityDate = registration.ActivityDate;
        }
        if (accountChanged || changed || device.StreakNextAtUtc is null)
        {
            device.StreakNextAtUtc = Now;
            device.StreakClaimId = Guid.NewGuid();
        }
    }

    private static void ValidateStreak(StreakDeviceRegistration registration)
    {
        _ = CalendarClock.Zone(registration.TimeZone);
        if (registration.Platform is not ("android" or "ios") || string.IsNullOrWhiteSpace(registration.Language)
            || registration.Language.Length > 20 || !ValidToken(registration.PushToStartToken) || !ValidToken(registration.ActivityToken)
            || (registration.ActivityToken is null) != (registration.ActivityDate is null)
            || (registration.ActivityDate is { } day && !DateOnly.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            || (registration.Platform == "android" && (registration.PushToStartToken is not null || registration.ActivityToken is not null)))
            throw new ValidationException("Invalid streak device configuration.");
    }

    private static bool ValidToken(string? token) => token is null || token.Length is >= 2 and <= 512 && token.Length % 2 == 0
        && token.All(Uri.IsHexDigit);

    private async Task WakeStreakDevicesAsync(Guid userId, CancellationToken ct)
    {
        var query = db.PushDevices.Where(d => d.UserId == userId && d.StreakPlatform != null);
        var claimId = Guid.NewGuid();
        if (db.Database.IsRelational())
            await query.ExecuteUpdateAsync(s => s.SetProperty(d => d.StreakNextAtUtc, Now).SetProperty(d => d.StreakClaimId, claimId), ct);
        else foreach (var device in await query.ToArrayAsync(ct))
        {
            device.StreakNextAtUtc = Now;
            device.StreakClaimId = claimId;
        }
    }
}
