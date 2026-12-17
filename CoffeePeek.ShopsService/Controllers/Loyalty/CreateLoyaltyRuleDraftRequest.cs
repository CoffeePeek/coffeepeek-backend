namespace CoffeePeek.ShopsService.Controllers.Loyalty;
/// <summary>For creation the business comes from the route, not from the request body.</summary>
public sealed record CreateLoyaltyRuleDraftRequest(Guid RequestId, CoffeePeek.Shops.Application.Features.Loyalty.LoyaltyRuleInput Rules);
