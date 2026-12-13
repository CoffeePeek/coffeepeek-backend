namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>One previously issued benefit on one unit of the specified line.</summary>
public sealed record LoyaltyCouponSelection(Guid CouponId, Guid LineId);
