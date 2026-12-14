namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record ClaimLoyaltyCampaignCommand(Guid ActorId, Guid CampaignId, Guid RequestId);
