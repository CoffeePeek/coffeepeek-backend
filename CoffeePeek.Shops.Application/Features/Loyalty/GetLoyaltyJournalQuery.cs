namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>GuestId limits the journal to one guest of this program.</summary>
public sealed record GetLoyaltyJournalQuery(Guid ActorId, Guid ShopId, Guid? GuestId = null, string? Cursor = null, int Limit = 50);
