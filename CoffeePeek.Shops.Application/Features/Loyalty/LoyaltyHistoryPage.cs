using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyHistoryPage(LoyaltyHistoryItem[] Items, string? NextCursor, DateTime ServerTime);
