namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>Short signed codes for café links and scanned visits. Nothing is stored.</summary>
public interface ILoyaltyVisitCodes
{
    string Issue(LoyaltyCodePurpose purpose, DateTime? expiresAtUtc, params Guid[] scope);

    /// <summary>Checks the signature only. The caller decides what an expired code means.</summary>
    bool Matches(string code, LoyaltyCodePurpose purpose, out DateTime? expiresAtUtc, params Guid[] scope);

    /// <summary>An ordinary café link that any camera opens.</summary>
    string Link(string shop, string code);
}
