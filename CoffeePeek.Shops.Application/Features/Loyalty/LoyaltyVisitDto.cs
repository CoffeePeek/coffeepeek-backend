using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>The confirmed drink, shown to the barista. A retry returns the same visit.</summary>
/// <param name="NextVisitAtUtc">When this café accepts the next drink; empty for a permanent discount.</param>
public sealed record LoyaltyVisitDto(Guid VisitId, Guid ShopId, string ShopName, LoyaltyVisitResult Result,
    LoyaltyVisitDrinkDto Drink, int Stamps, int StampsNeeded, bool BenefitReady, LoyaltyBenefitKind BenefitKind,
    int? DiscountPercent, DateTime CreatedAtUtc, DateTime? NextVisitAtUtc);
