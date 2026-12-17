using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyOwnerProgramDto(Guid BusinessId, Guid ProgramId, string Name, LoyaltyProgramStatus Status, long Revision, LoyaltyRuleInput Draft, LoyaltyRuleDto? PublishedRule);
