using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>What the barista has to do after the scan. Says nothing about who the guest is.</summary>
/// <param name="Stamps">On the card right after this drink.</param>
public sealed record LoyaltyShownVisitDto(Guid VisitId, LoyaltyVisitResult Result, LoyaltyVisitDrinkDto Drink,
    int Stamps, int StampsNeeded, LoyaltyBenefitKind BenefitKind, int? DiscountPercent, DateTime CreatedAtUtc);
