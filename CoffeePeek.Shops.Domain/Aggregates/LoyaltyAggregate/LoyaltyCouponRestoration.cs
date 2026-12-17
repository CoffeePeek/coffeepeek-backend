using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

public sealed class LoyaltyCouponRestoration
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid BusinessId { get; private set; }
    public Guid CouponId { get; private set; }
    public Guid OriginRedemptionId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Reason { get; private set; } = "";
    public DateTime CreatedAtUtc { get; private set; }

    private LoyaltyCouponRestoration() { }

    public LoyaltyCouponRestoration(Guid businessId, Guid couponId, Guid originRedemptionId, Guid actorId, string reason, DateTime createdAtUtc)
    {
        BusinessId = LoyaltyValidation.Id(businessId);
        CouponId = LoyaltyValidation.Id(couponId);
        OriginRedemptionId = LoyaltyValidation.Id(originRedemptionId);
        ActorId = LoyaltyValidation.Id(actorId);
        Reason = LoyaltyValidation.Text(reason, 2000);
        CreatedAtUtc = LoyaltyValidation.Utc(createdAtUtc);
    }
}
