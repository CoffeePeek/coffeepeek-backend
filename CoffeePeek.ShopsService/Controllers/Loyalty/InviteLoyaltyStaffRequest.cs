namespace CoffeePeek.ShopsService.Controllers.Loyalty;
/// <summary>Input for the authenticated Loyalty access operation; the actor comes from the gateway.</summary>
/// <param name="RequestId">Stable command identity.</param>
/// <param name="RecipientUserId">Existing intended recipient.</param>
/// <param name="PointIds">Distinct Loyalty point identities.</param>
/// <param name="ExpiresAtUtc">UTC expiry within seven days.</param>
public sealed record InviteLoyaltyStaffRequest(Guid RequestId, Guid RecipientUserId, Guid[] PointIds, DateTime ExpiresAtUtc);
