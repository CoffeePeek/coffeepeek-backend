using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Application.Features.Loyalty;
public sealed record LoyaltyProgramSummary(Guid ProgramId, string PublishedName, string? DraftName, LoyaltyProgramStatus Status, long Revision);
