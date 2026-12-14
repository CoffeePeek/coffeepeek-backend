using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

public sealed class LoyaltyCampaign
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid BusinessId { get; private set; }
    public Guid ProgramId { get; private set; }
    public string Name { get; private set; } = "";
    public LoyaltyCampaignKind Kind { get; private set; }
    public decimal? DiscountPercent { get; private set; }
    private Guid[] _drinkIds = [];
    public Guid[] DrinkIds => _drinkIds.ToArray();
    public int Limit { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public bool Published { get; private set; } = false;
    public bool Stopped { get; private set; } = false;
    public int IssuedCount { get; private set; } = 0;
    public long Revision { get; private set; } = 0;

    private LoyaltyCampaign() { }

    public LoyaltyCampaign(Guid businessId, Guid programId, string name, LoyaltyCampaignKind kind, decimal? discountPercent, Guid[] drinkIds, int limit, DateTime expiresAtUtc, DateTime createdAtUtc)
    {
        BusinessId = LoyaltyValidation.Id(businessId);
        ProgramId = LoyaltyValidation.Id(programId);
        Name = LoyaltyValidation.Text(name, 200);
        Kind = LoyaltyValidation.Defined(kind);
        DiscountPercent = discountPercent;
        _drinkIds = LoyaltyValidation.DrinkIds(drinkIds);
        Limit = LoyaltyValidation.Positive(limit);
        ExpiresAtUtc = LoyaltyValidation.Utc(expiresAtUtc);
        CreatedAtUtc = LoyaltyValidation.Utc(createdAtUtc);
        if (ExpiresAtUtc <= CreatedAtUtc) throw new DomainException("Loyalty expiry must be after creation.");
        if (Kind == LoyaltyCampaignKind.Percent ? DiscountPercent is null or <= 0 or > 100 : DiscountPercent is not null)
            throw new DomainException("Campaign benefit is invalid.");
    }

    public void Edit(string name, LoyaltyCampaignKind kind, decimal? percent, Guid[] drinks,
        int limit, DateTime expiry, long expectedRevision, DateTime now)
    {
        RequireRevision(expectedRevision);
        if (Published) throw new ConflictException("Published campaign terms are immutable.", "RULES_CHANGED");
        if (expiry <= LoyaltyValidation.Utc(now)) throw new DomainException("Campaign must end in the future.");
        var next = new LoyaltyCampaign(BusinessId, ProgramId, name, kind, percent, drinks, limit, expiry, CreatedAtUtc);
        Name = next.Name; Kind = next.Kind; DiscountPercent = next.DiscountPercent;
        _drinkIds = next.DrinkIds; Limit = next.Limit; ExpiresAtUtc = next.ExpiresAtUtc;
        Revision = checked(Revision + 1);
    }
    public void Publish(long expectedRevision, DateTime now)
    {
        RequireRevision(expectedRevision);
        if (Published || ExpiresAtUtc <= LoyaltyValidation.Utc(now))
            throw new ConflictException("Campaign cannot be published.", "RULES_CHANGED");
        Published = true;
        Revision = checked(Revision + 1);
    }
    public LoyaltyCoupon CreateClaim(LoyaltyMembership member, DateTime now)
    {
        if (member.BusinessId != BusinessId || member.ProgramId != ProgramId)
            throw new NotFoundException("Loyalty resource not found.", "RESOURCE_NOT_FOUND");
        if (!Published || Stopped || ExpiresAtUtc <= LoyaltyValidation.Utc(now))
            throw new ConflictException("Campaign is unavailable.", "COUPON_UNAVAILABLE");
        if (IssuedCount >= Limit) throw new ConflictException("Campaign is full.", "CAMPAIGN_LIMIT_REACHED");
        return new LoyaltyCoupon(BusinessId, member.Id, member.UserId, Id, null, null, DrinkIds,
            DiscountPercent, ExpiresAtUtc, now);
    }

    public void StopIssuance(long expectedRevision)
    {
        RequireRevision(expectedRevision);
        if (!Published || Stopped) throw new ConflictException("Campaign state changed.", "RULES_CHANGED");
        Stopped = true;
        Revision = checked(Revision + 1);
    }
    private void RequireRevision(long expectedRevision)
    {
        if (expectedRevision != Revision) throw new ConflictException("Campaign revision changed.", "RULES_CHANGED");
    }
}
