namespace CoffeePeek.Shops.Application.Features.Loyalty;

public interface ILoyaltyPresentationStore
{
    Task<LoyaltyCheckinDto> CheckinAsync(LoyaltyCheckinCommand command, CancellationToken ct);
    Task<LoyaltyPresentationDto> IssueAsync(IssueLoyaltyPresentationCommand command, CancellationToken ct);
    Task<LoyaltyResolvedPresentationDto> ResolveAsync(ResolveLoyaltyPresentationQuery query, CancellationToken ct);
    Task<LoyaltyOrderOutcomeDto> OutcomeAsync(GetLoyaltyOrderQuery query, CancellationToken ct);
}
