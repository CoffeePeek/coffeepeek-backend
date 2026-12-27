namespace CoffeePeek.Account.Application.Features.Notifications;

/// <param name="EndedActivity">With <paramref name="Retry"/>: the Live Activity is already over and only the old notification is left to clear.</param>
public sealed record StreakSendResult(bool Accepted, bool StartedActivity = false, bool Retry = false, bool EndedActivity = false);
