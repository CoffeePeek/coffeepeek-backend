namespace CoffeePeek.ShopsService.Controllers.Loyalty;
/// <summary>Input for the Loyalty program operation. The actor is always server-authenticated.</summary>
public sealed record LoyaltyRuleDraftRequest(Guid RequestId, CoffeePeek.Shops.Application.Features.Loyalty.LoyaltyRuleInput Rules, Guid BusinessId = default, long ExpectedRevision = 0);
