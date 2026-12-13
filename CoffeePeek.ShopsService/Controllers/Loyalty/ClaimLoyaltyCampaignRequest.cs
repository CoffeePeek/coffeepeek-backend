namespace CoffeePeek.ShopsService.Controllers.Loyalty;

/// <summary>Unique retry identity. Campaign is selected by path and membership by the signed-in user.</summary>
public sealed record ClaimLoyaltyCampaignRequest(Guid RequestId);
