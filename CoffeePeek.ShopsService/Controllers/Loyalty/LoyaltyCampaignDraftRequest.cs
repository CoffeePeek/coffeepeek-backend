namespace CoffeePeek.ShopsService.Controllers.Loyalty;
/// <summary>Input for the Loyalty program operation. The actor is always server-authenticated.</summary>
public sealed record LoyaltyCampaignDraftRequest(Guid RequestId, CoffeePeek.Shops.Application.Features.Loyalty.LoyaltyCampaignInput Terms, Guid BusinessId, long ExpectedRevision = 0);
