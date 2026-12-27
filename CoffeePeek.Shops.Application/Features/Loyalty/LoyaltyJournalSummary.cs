namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>Stamps, benefits and guests leave out cancelled stamps.</summary>
public sealed record LoyaltyJournalSummary(DateTime FromUtc, DateTime ToUtc, int Stamps, int Benefits, int Guests, int CancelledStamps,
    LoyaltyFlaggedGuest[] FlaggedGuests);
