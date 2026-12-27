namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>A hint for the owner, never an automatic block.</summary>
public sealed record LoyaltyFlaggedGuest(Guid GuestId, int Visits, int RepeatAttempts, bool OftenAtLimit, bool PrintedQrOnly);
