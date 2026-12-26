namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

public enum LoyaltyBenefitKind
{
    /// <summary>The drink after a completed round is free.</summary>
    FreeDrink = 0,

    /// <summary>The drink after a completed round is discounted.</summary>
    DrinkDiscount = 1,

    /// <summary>The selected drinks are always discounted. No stamps are collected.</summary>
    PermanentDiscount = 2,
}
