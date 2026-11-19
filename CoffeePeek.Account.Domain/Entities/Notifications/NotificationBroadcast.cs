namespace CoffeePeek.Account.Domain.Entities.Notifications;

public sealed class NotificationBroadcast
{
    public Guid Id { get; set; }
    public Guid CreatedByUserId { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public Guid? AfterUserId { get; set; }
    public int TotalUsers { get; set; }
    public int QueuedUsers { get; set; }
}
