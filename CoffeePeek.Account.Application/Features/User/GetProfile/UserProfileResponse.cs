namespace CoffeePeek.Account.Application.Features.User.GetProfile;

public record UserProfileResponse(
    string UserName,
    string Email,
    DateTime CreatedAtUtc,
    string? About,
    string? AvatarUrl,
    int CheckInCount,
    int AddedShopsCount
)
{
    public bool UsernameSelectionRequired { get; init; }
    public bool EmailConfirmed { get; init; }
    public int AddedRoastersCount { get; init; }
    public int FollowersCount { get; init; }
    public string? City { get; init; }
    public string? Instagram { get; init; }
    public string? Threads { get; init; }
    public string? Telegram { get; init; }
    public CoffeePeek.Contract.Dtos.PublicAddresses.PublicAddressDto? Address { get; init; }
}
