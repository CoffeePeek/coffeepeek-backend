using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyPublicProgramDto(Guid ProgramId, Guid BusinessId, string Name, LoyaltyProgramStatus Status, LoyaltyRuleDto Rule, LoyaltyPublicPointDto[] Points, LoyaltyPublicCampaignDto[] Campaigns, DateTime ServerTime);
