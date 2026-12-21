namespace CoffeePeek.Account.Application.Features.Notifications;

public sealed record StreakDecision(StreakStage Send, DateTimeOffset NextAt, string Day,
    StreakStage PersistStage, string? StartedActivityDay);
