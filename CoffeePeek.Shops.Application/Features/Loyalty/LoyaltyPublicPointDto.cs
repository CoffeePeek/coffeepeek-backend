using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyPublicPointDto(Guid PointId, Guid ShopId, string Name, string? Slug);
