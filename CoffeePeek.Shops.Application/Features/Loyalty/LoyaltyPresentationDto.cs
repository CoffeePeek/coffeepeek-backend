namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record LoyaltyPresentationDto(string Token, DateTime ServerTime, DateTime ExpiresAt)
{
    public override string ToString() => nameof(LoyaltyPresentationDto);
}
