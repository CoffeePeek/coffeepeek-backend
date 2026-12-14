namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record PublishLoyaltyCampaignCommand(Guid ActorId, Guid BusinessId, Guid CampaignId, Guid RequestId, long ExpectedRevision);
