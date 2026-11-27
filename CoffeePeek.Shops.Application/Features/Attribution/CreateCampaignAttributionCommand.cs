using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Application message for the attribution-owned transaction.</summary>
public sealed record CreateCampaignAttributionCommand(AttributionCreateCampaignRequest Request, AttributionCall Call);
