using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

/// <summary>What the guest receives and how the café limits the stamps guests add themselves.</summary>
public sealed record LoyaltyGuestTerms
{
    public const int DefaultStampIntervalHours = 3;
    public const int MaxStampIntervalHours = 168;
    public const int MaxStampValidityDays = 3650;

    public LoyaltyBenefitKind BenefitKind { get; }
    public int? DiscountPercent { get; }
    public int StampIntervalHours { get; }
    public bool PrintedQrStamps { get; }
    public int? StampValidityDays { get; }

    public LoyaltyGuestTerms(LoyaltyBenefitKind benefitKind = LoyaltyBenefitKind.FreeDrink, int? discountPercent = null,
        int stampIntervalHours = DefaultStampIntervalHours, bool printedQrStamps = true, int? stampValidityDays = null)
    {
        BenefitKind = LoyaltyValidation.Defined(benefitKind);
        if (benefitKind == LoyaltyBenefitKind.FreeDrink ? discountPercent is not null : discountPercent is not (>= 1 and <= 99))
            throw new DomainException("A discount needs one to ninety-nine percent; a free drink needs none.");
        if (stampIntervalHours is < 1 or > MaxStampIntervalHours)
            throw new DomainException("The stamp interval must be between one hour and one week.");
        if (stampValidityDays is < 1 or > MaxStampValidityDays)
            throw new DomainException("Stamps can stay valid from one day to ten years.");
        DiscountPercent = discountPercent;
        StampIntervalHours = stampIntervalHours;
        PrintedQrStamps = printedQrStamps;
        StampValidityDays = stampValidityDays;
    }

    /// <summary>A permanent discount has no round, so its stored threshold is always one.</summary>
    internal int Threshold(int value) => BenefitKind != LoyaltyBenefitKind.PermanentDiscount || value == 1
        ? LoyaltyValidation.Positive(value)
        : throw new DomainException("A permanent discount does not collect stamps.");
}
