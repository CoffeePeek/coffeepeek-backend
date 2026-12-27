using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>GuestId is the card of this program, not the account: the owner tells guests apart without learning who they are.</summary>
public sealed record LoyaltyJournalItem(Guid VisitId, DateTime CreatedAtUtc, Guid GuestId, LoyaltyVisitDrinkDto Drink, LoyaltyQrKind Qr,
    LoyaltyVisitResult Result, DateTime? RepeatAttemptAtUtc, LoyaltyStampCancellation? Cancellation, bool CanCancel);
