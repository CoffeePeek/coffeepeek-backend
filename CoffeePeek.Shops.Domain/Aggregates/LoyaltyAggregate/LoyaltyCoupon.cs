using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

public sealed class LoyaltyCoupon
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid BusinessId { get; private set; }
    public Guid MembershipId { get; private set; }
    public Guid UserId { get; private set; }
    public Guid? CampaignId { get; private set; }
    public Guid? SourceOrderId { get; private set; }
    public int? SourceCycle { get; private set; }
    private Guid[] _drinkIds = [];
    public Guid[] DrinkIds => _drinkIds.ToArray();
    public decimal? DiscountPercent { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public LoyaltyCouponStatus Status { get; private set; } = LoyaltyCouponStatus.Available;
    public long Revision { get; private set; } = 0;

    private LoyaltyCoupon() { }

    public static LoyaltyCoupon ForCompletedCycle(LoyaltyMembership card, Guid orderId, int cycle, Guid[] drinks,
        int validityDays, bool appliedInOrder, DateTime issuedAt)
    {
        var gift = new LoyaltyCoupon(card.BusinessId, card.Id, card.UserId, null, orderId, cycle, drinks, null,
            issuedAt.AddDays(validityDays), issuedAt);
        if (appliedInOrder)
        {
            gift.Status = LoyaltyCouponStatus.Used;
            gift.Revision++;
        }
        return gift;
    }

    public LoyaltyCoupon(Guid businessId, Guid membershipId, Guid userId, Guid? campaignId, Guid? sourceOrderId, int? sourceCycle, Guid[] drinkIds, decimal? discountPercent, DateTime expiresAtUtc, DateTime createdAtUtc)
    {
        BusinessId = LoyaltyValidation.Id(businessId);
        MembershipId = LoyaltyValidation.Id(membershipId);
        UserId = LoyaltyValidation.Id(userId);
        CampaignId = LoyaltyValidation.OptionalId(campaignId);
        SourceOrderId = LoyaltyValidation.OptionalId(sourceOrderId);
        SourceCycle = sourceCycle;
        _drinkIds = LoyaltyValidation.DrinkIds(drinkIds);
        DiscountPercent = discountPercent;
        ExpiresAtUtc = LoyaltyValidation.Utc(expiresAtUtc);
        CreatedAtUtc = LoyaltyValidation.Utc(createdAtUtc);
        if (ExpiresAtUtc <= CreatedAtUtc) throw new DomainException("Loyalty expiry must be after creation.");
        if ((CampaignId is null) == (SourceOrderId is null) || (SourceOrderId.HasValue != (SourceCycle is > 0)) || (CampaignId.HasValue && SourceCycle is not null))
            throw new DomainException("A coupon requires exactly one valid campaign or reward origin.");
        if (SourceOrderId.HasValue && DiscountPercent.HasValue) throw new DomainException("A card reward must be a gift.");
        if (DiscountPercent is <= 0 or > 100) throw new DomainException("Coupon discount is invalid.");
    }
}
