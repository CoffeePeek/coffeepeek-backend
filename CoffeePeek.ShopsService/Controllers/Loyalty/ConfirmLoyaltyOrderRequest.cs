using System.Text.Json.Serialization;

namespace CoffeePeek.ShopsService.Controllers.Loyalty;

/// <summary>Order identity comes from the route and staff identity from the signed gateway context.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ConfirmLoyaltyOrderRequest(Guid RequestId, Guid QuoteId, int QuoteRevision, bool PaymentConfirmed);
