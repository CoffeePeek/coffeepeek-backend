using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyHistoryItem(Guid EntryId, LoyaltyLedgerKind Kind, int StampDelta, Guid? OrderId, Guid? CouponId, Guid? OriginEntryId, DateTime CreatedAtUtc);
