namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyPage<T>(T[] Items, string? NextCursor, DateTime ServerTime);
