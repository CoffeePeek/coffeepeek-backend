namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <param name="Id">The same from the invitation until the access is removed.</param>
/// <param name="UserName">Empty when the account is deleted or blocked.</param>
/// <param name="ExpiresAtUtc">The invitation's end; empty once it is accepted.</param>
public sealed record LoyaltyBaristaDto(Guid Id, string? UserName, string? ProfilePath, string? AvatarUrl,
    LoyaltyBaristaStatus Status, DateTime SinceUtc, DateTime? ExpiresAtUtc);
