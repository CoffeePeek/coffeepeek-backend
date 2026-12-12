using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyCardDto(Guid MembershipId, Guid BusinessId, Guid ProgramId, string ProgramName, LoyaltyProgramStatus ProgramStatus, int Progress, LoyaltyRuleDto Rule, LoyaltyRuleDto? NextRule, bool CanAccrue);
