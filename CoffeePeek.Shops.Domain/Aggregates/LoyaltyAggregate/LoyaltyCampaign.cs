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
}
