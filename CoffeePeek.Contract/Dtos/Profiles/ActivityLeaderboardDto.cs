namespace CoffeePeek.Contract.Dtos.Profiles;

/// <summary>People ordered by their public actions in the period; equal numbers share a rank (1, 1, 3).</summary>
public sealed record ActivityLeaderboardDto(string Period, DateTime? StartsAtUtc, DateTime? EndsAtUtc, int TotalCount,
    ActivityLeaderboardRowDto[] Items, ActivityLeaderboardRowDto? Me);
