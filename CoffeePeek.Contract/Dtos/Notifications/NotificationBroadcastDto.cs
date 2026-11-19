namespace CoffeePeek.Contract.Dtos.Notifications;

public sealed record NotificationBroadcastDto(
    Guid Id, string Title, string Body, DateTime CreatedAtUtc, DateTime ExpiresAtUtc,
    DateTime? CompletedAtUtc, int TotalUsers, int QueuedUsers);
