namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
public sealed class LoyaltyInvitationPoint
{
    public Guid BusinessId { get; private set; }
    public Guid InvitationId { get; private set; }
    public Guid PointId { get; private set; }
    private LoyaltyInvitationPoint() { }
    public LoyaltyInvitationPoint(Guid businessId, Guid invitationId, Guid pointId)
    {
        BusinessId = LoyaltyValidation.Id(businessId);
        InvitationId = LoyaltyValidation.Id(invitationId);
        PointId = LoyaltyValidation.Id(pointId);
    }
}
