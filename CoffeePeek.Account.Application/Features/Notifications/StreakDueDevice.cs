namespace CoffeePeek.Account.Application.Features.Notifications;

public sealed record StreakDueDevice(Guid Id, Guid UserId, Guid DeviceRevision, Guid ClaimId, string Token,
    string Platform, string TimeZone, string Language, string? PushToStartToken,
    string? ActivityToken, string? ActivityDate, string? LastDay, StreakStage LastStage,
    string? StartedActivityDay);
