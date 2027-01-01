using CoffeePeek.Contract.Dtos.PublicAddresses;

namespace CoffeePeek.Contract.Dtos.Profiles;

/// <summary>Every check-in, accepted edit and added coffee shop or roaster is one action.</summary>
public sealed record ActivityLeaderboardRowDto(int Rank, string UserName, string? AvatarUrl, PublicAddressDto Address,
    int Actions, int CheckIns, int Additions, int Edits);
