using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>The guest's card at this café and what the next drink brings. Reading it changes nothing.</summary>
/// <param name="StampsNeeded">Paid drinks before the benefit; zero for a permanent discount.</param>
/// <param name="Drinks">Only the drinks that fit <paramref name="NextResult"/>.</param>
/// <param name="NextVisitAtUtc">When the limit ends, only while it is active.</param>
public sealed record LoyaltyVisitPreviewDto(Guid ShopId, string ShopName, string ProgramName, LoyaltyVisitStatus Status,
    int Stamps, int StampsNeeded, LoyaltyVisitResult NextResult, LoyaltyBenefitKind BenefitKind, int? DiscountPercent,
    LoyaltyVisitDrinkDto[] Drinks, Guid? SuggestedDrinkId, string? VisitToken, DateTime? VisitTokenExpiresAtUtc,
    DateTime? NextVisitAtUtc, DateTime ServerTime)
{
    public override string ToString() => nameof(LoyaltyVisitPreviewDto);
}
