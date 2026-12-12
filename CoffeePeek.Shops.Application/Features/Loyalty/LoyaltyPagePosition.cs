using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyPagePosition(Guid ActorId, string Scope, DateTime CreatedAtUtc, int Kind, Guid Id);
