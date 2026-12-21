namespace CoffeePeek.Account.Application.Features.Notifications;

public sealed record StreakSendResult(bool Accepted, bool StartedActivity = false, bool Retry = false);
