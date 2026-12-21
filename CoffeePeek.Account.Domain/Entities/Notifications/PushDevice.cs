namespace CoffeePeek.Account.Domain.Entities.Notifications;

public sealed class PushDevice
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Token { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public Guid Revision { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public string? StreakPlatform { get; set; }
    public string? StreakTimeZone { get; set; }
    public string? StreakLanguage { get; set; }
    public string? StreakStartToken { get; set; }
    public string? StreakActivityToken { get; set; }
    public string? StreakActivityDate { get; set; }
    public string? StreakLastDay { get; set; }
    public int StreakLastStage { get; set; }
    public string? StreakStartedActivityDay { get; set; }
    public DateTime? StreakNextAtUtc { get; set; }
    public Guid StreakClaimId { get; set; }
}
