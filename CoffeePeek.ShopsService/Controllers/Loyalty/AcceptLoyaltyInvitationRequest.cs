namespace CoffeePeek.ShopsService.Controllers.Loyalty;
/// <summary>Input for the authenticated Loyalty access operation; the actor comes from the gateway.</summary>
/// <param name="BusinessId">Loyalty business identity.</param>
/// <param name="RequestId">Stable acceptance identity.</param>
/// <param name="OneTimeToken">Opaque invitation token, sent only in the body.</param>
public sealed record AcceptLoyaltyInvitationRequest(Guid BusinessId, Guid RequestId, string OneTimeToken);
