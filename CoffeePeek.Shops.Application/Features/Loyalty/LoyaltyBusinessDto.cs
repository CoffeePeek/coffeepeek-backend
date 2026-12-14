using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyBusinessDto(Guid BusinessId, string Name, Guid[] PointIds, Guid[] ShopIds);
