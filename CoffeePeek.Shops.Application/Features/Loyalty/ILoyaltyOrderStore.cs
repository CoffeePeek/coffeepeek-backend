namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>One staff workflow, not an alternative award API. Public transport is intentionally deferred.</summary>
public interface ILoyaltyOrderStore
{
    Task<LoyaltyQuote> QuoteAsync(LoyaltyQuoteInput input, CancellationToken ct);
    Task<LoyaltyOrderOutcomeDto> ConfirmAsync(LoyaltyOrderDecision decision, bool paymentConfirmed, CancellationToken ct);
    Task<LoyaltyOrderOutcomeDto> CancelAsync(LoyaltyOrderDecision decision, CancellationToken ct);
}
