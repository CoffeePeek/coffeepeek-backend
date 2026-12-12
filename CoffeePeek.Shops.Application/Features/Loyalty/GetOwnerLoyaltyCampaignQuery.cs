namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record GetOwnerLoyaltyCampaignQuery(Guid ActorId, Guid BusinessId, Guid CampaignId);
