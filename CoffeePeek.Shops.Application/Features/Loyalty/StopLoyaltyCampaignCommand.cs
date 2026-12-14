namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record StopLoyaltyCampaignCommand(Guid ActorId, Guid BusinessId, Guid CampaignId, Guid RequestId, long ExpectedRevision);
