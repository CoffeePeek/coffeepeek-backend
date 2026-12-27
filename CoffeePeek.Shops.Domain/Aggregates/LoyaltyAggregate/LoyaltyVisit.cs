using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

/// <summary>One drink the guest confirmed after scanning the café QR. The ledger holds the stamps it moved.</summary>
public sealed class LoyaltyVisit
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid BusinessId { get; private set; }
    public Guid MembershipId { get; private set; }
    public Guid PointId { get; private set; }
    public Guid RuleVersionId { get; private set; }
    public Guid DrinkId { get; private set; }
    public LoyaltyQrKind Qr { get; private set; }
    public Guid? ShownByUserId { get; private set; }
    public LoyaltyVisitResult Result { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>When the guest first scanned a working QR again while this drink still held the limit.</summary>
    public DateTime? RepeatAttemptAtUtc { get; private set; }

    private LoyaltyVisit() { }

    public LoyaltyVisit(LoyaltyMembership card, Guid pointId, Guid drinkId, LoyaltyQrKind qr, Guid? shownByUserId,
        LoyaltyVisitResult result, DateTime createdAtUtc)
    {
        BusinessId = card.BusinessId;
        MembershipId = card.Id;
        RuleVersionId = card.RuleVersionId;
        PointId = LoyaltyValidation.Id(pointId);
        DrinkId = LoyaltyValidation.Id(drinkId);
        Qr = LoyaltyValidation.Defined(qr);
        ShownByUserId = LoyaltyValidation.OptionalId(shownByUserId);
        if ((qr == LoyaltyQrKind.Phone) != shownByUserId.HasValue)
            throw new DomainException("Only a phone QR has a person who showed it.");
        Result = LoyaltyValidation.Defined(result);
        CreatedAtUtc = LoyaltyValidation.Utc(createdAtUtc);
    }
}
