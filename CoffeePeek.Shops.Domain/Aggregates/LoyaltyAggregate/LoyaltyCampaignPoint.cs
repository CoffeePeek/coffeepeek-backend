namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
public sealed class LoyaltyCampaignPoint
{
    public Guid BusinessId { get; private set; }
    public Guid CampaignId { get; private set; }
    public Guid PointId { get; private set; }
    private LoyaltyCampaignPoint() { }
    public LoyaltyCampaignPoint(Guid businessId, Guid parentId, Guid pointId)
    {
        BusinessId = LoyaltyValidation.Id(businessId);
        CampaignId = LoyaltyValidation.Id(parentId);
        PointId = LoyaltyValidation.Id(pointId);
    }
}
