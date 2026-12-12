namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record CreateLoyaltyCampaignCommand(Guid ActorId, Guid BusinessId, Guid ProgramId, Guid RequestId, LoyaltyCampaignInput Terms);
