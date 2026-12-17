using CoffeePeek.Shared.Kernel.Exceptions;
namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
public sealed class LoyaltyStaffGrant
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid BusinessId { get; private set; }
    public Guid InvitationId { get; private set; }
    public Guid UserId { get; private set; }
    public long Revision { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }
    public Guid? RevokedByUserId { get; private set; }
    public Guid? RevokeRequestId { get; private set; }
    private LoyaltyStaffGrant() { }
    public LoyaltyStaffGrant(Guid businessId, Guid invitationId, Guid userId, DateTime now)
    {
        BusinessId = LoyaltyValidation.Id(businessId);
        InvitationId = LoyaltyValidation.Id(invitationId);
        UserId = LoyaltyValidation.Id(userId);
        CreatedAtUtc = LoyaltyValidation.Utc(now);
    }
    public void Revoke(Guid actor, Guid requestId, long expectedRevision, DateTime now)
    {
        if (!IsActive || expectedRevision != Revision)
            throw new ConflictException("Grant revision changed.");
        RevokedByUserId = LoyaltyValidation.Id(actor);
        RevokeRequestId = LoyaltyValidation.Id(requestId);
        RevokedAtUtc = LoyaltyValidation.Utc(now);
        IsActive = false;
        Revision = checked(Revision + 1);
    }
}
