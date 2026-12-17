namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
public sealed class LoyaltyRulePoint
{
    public Guid BusinessId { get; private set; }
    public Guid RuleVersionId { get; private set; }
    public Guid PointId { get; private set; }
    private LoyaltyRulePoint() { }
    public LoyaltyRulePoint(Guid businessId, Guid parentId, Guid pointId)
    {
        BusinessId = LoyaltyValidation.Id(businessId);
        RuleVersionId = LoyaltyValidation.Id(parentId);
        PointId = LoyaltyValidation.Id(pointId);
    }
}
