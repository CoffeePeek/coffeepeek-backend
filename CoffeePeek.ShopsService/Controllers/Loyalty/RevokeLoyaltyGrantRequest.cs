namespace CoffeePeek.ShopsService.Controllers.Loyalty;
/// <summary>Input for the authenticated Loyalty access operation; the actor comes from the gateway.</summary>
/// <param name="BusinessId">Loyalty business identity.</param>
/// <param name="RequestId">Stable revocation identity.</param>
/// <param name="ExpectedRevision">Last observed grant revision.</param>
public sealed record RevokeLoyaltyGrantRequest(Guid BusinessId, Guid RequestId, long ExpectedRevision);
