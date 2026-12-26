namespace CoffeePeek.Shops.Persistance.Configuration.Loyalty;

/// <summary>Drafts and published rules store the same guest terms and keep the same database guard.</summary>
internal static class LoyaltyGuestTermsSql
{
    internal const string Check =
        """("BenefitKind" = 0 AND "DiscountPercent" IS NULL OR "BenefitKind" IN (1, 2) AND "DiscountPercent" IS NOT NULL AND "DiscountPercent" BETWEEN 1 AND 99) AND ("BenefitKind" <> 2 OR "Threshold" = 1) AND "StampIntervalHours" BETWEEN 1 AND 168 AND ("StampValidityDays" IS NULL OR "StampValidityDays" > 0)""";
}
