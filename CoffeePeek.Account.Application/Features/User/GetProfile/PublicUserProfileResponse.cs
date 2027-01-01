using System.Text.Json.Serialization;

namespace CoffeePeek.Account.Application.Features.User.GetProfile;

public record PublicUserProfileResponse(
    string UserName,
    DateTime CreatedAtUtc,
    string? About,
    string? AvatarUrl,
    int CheckInCount,
    int AddedShopsCount)
{
    public Guid AuthorId { get; init; }
    public bool IsBlockedByViewer { get; init; }
    public int AddedRoastersCount { get; init; }
    public int FollowersCount { get; init; }
    public bool IsFollowing { get; init; }
    /// <summary>Public check-in streak in UTC calendar days; 0 when there is none.</summary>
    public int CurrentStreakDays { get; init; }
    public string? City { get; init; }
    /// <summary>Social network names without "@" or a link; null when the author has not set one.</summary>
    public string? Instagram { get; init; }
    public string? Threads { get; init; }
    [JsonPropertyName("tiktok")] public string? TikTok { get; init; }
    /// <summary>Available coffee shops in the author's want-to-try list; null while the number is unknown.</summary>
    public int? WantToTryCount { get; init; }
    /// <summary>Place in the author's city this month; null without a city, without accepted check-ins or while unknown.</summary>
    public int? LeaderboardRank { get; init; }
}
