namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
public sealed class LoyaltyGrantPoint
{
    public Guid BusinessId { get; private set; }
    public Guid GrantId { get; private set; }
    public Guid PointId { get; private set; }
    private LoyaltyGrantPoint() { }
    public LoyaltyGrantPoint(Guid businessId, Guid grantId, Guid pointId)
    {
        BusinessId = LoyaltyValidation.Id(businessId);
        GrantId = LoyaltyValidation.Id(grantId);
        PointId = LoyaltyValidation.Id(pointId);
    }
}
