namespace CoffeePeek.Account.Application.Features.Notifications;

public sealed record StreakDeviceRegistration(string Platform, string TimeZone, string Language,
    string? PushToStartToken = null, string? ActivityToken = null, string? ActivityDate = null);
