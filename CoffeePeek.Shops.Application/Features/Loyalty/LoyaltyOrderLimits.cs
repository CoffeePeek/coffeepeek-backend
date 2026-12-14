namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>Operational safety ceilings, not program rules. Supplied by the server, never the client.</summary>
public sealed record LoyaltyOrderLimits(int MaxLines = 50, int MaxUnits = 200);
