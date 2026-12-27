namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record GetLoyaltyJournalSummaryQuery(Guid ActorId, Guid ShopId, DateTimeOffset From, DateTimeOffset To);
