namespace CoffeePeek.Moderation.Infrastructure.Notifications;

public sealed class TelegramModerationOptions
{
    public string BotToken { get; set; } = "";
    public string ChatId { get; set; } = "";
    public string RelayUrl { get; set; } = "";
    public Guid ModeratorUserId { get; set; }
    public string MiniAppPath { get; set; } = "";
    public bool IsPrivateChat => long.TryParse(ChatId, out var id) && id > 0;
    public string AdminBaseUrl { get; set; } = "https://platform-admin.coffeepeek.by";
}
