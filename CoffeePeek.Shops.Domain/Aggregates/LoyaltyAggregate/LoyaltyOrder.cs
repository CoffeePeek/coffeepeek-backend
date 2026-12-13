using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

public sealed class LoyaltyOrder
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid BusinessId { get; private set; }
    public Guid ClientOrderId { get; private set; }
    public Guid MembershipId { get; private set; }
    public Guid PointId { get; private set; }
    public Guid? SelectedCouponId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Fingerprint { get; private set; } = "";
    public DateTime ExpiresAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public LoyaltyOrderState State { get; private set; } = LoyaltyOrderState.Reserved;
    public int QuoteRevision { get; private set; } = 1;
    public long Revision { get; private set; } = 0;

    private LoyaltyOrder() { }

    public LoyaltyOrder(Guid businessId, Guid clientOrderId, Guid membershipId, Guid pointId, Guid actorId, string fingerprint, DateTime expiresAtUtc, DateTime createdAtUtc, Guid? selectedCouponId = null)
    {
        BusinessId = LoyaltyValidation.Id(businessId);
        ClientOrderId = LoyaltyValidation.Id(clientOrderId);
        MembershipId = LoyaltyValidation.Id(membershipId);
        PointId = LoyaltyValidation.Id(pointId);
        ActorId = LoyaltyValidation.Id(actorId);
        SelectedCouponId = LoyaltyValidation.OptionalId(selectedCouponId);
        Fingerprint = LoyaltyValidation.Text(fingerprint, 64);
        ExpiresAtUtc = LoyaltyValidation.Utc(expiresAtUtc);
        CreatedAtUtc = LoyaltyValidation.Utc(createdAtUtc);
        if (ExpiresAtUtc <= CreatedAtUtc) throw new DomainException("Loyalty expiry must be after creation.");
        ValidateFingerprint();
    }

    private void ValidateFingerprint()
    {
        if (Fingerprint.Length != 64 || !Fingerprint.All(Uri.IsHexDigit))
            throw new DomainException("A SHA-256 fingerprint is required.");
    }
}
