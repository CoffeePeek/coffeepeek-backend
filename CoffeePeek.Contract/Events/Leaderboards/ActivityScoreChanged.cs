using CoffeePeek.Shared.Kernel.Leaderboards;

namespace CoffeePeek.Contract.Events.Leaderboards;

/// <summary>Legacy wire type retained only to drain messages queued before leaderboard retirement.</summary>
public sealed record ActivityScoreChanged(LeaderboardActivityKind Kind, Guid SourceId, Guid UserId,
    long Version, bool IsEligible, DateTime? CreditedAtUtc);
