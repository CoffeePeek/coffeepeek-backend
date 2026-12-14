namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record EditLoyaltyCampaignCommand(Guid ActorId, Guid BusinessId, Guid CampaignId, Guid RequestId, long ExpectedRevision, LoyaltyCampaignInput Terms);
