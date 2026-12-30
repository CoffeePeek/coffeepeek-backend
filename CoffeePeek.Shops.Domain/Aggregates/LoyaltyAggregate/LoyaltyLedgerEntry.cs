using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

public sealed class LoyaltyLedgerEntry
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid BusinessId { get; private set; }
    public Guid MembershipId { get; private set; }
    public Guid ActorId { get; private set; }
    public Guid? OrderId { get; private set; }
    public Guid? CouponId { get; private set; }
    public Guid? OriginEntryId { get; private set; }
    public Guid? VisitId { get; private set; }
    public LoyaltyLedgerKind Kind { get; private set; }
    public int StampDelta { get; private set; }
    public string? Reason { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    private LoyaltyLedgerEntry() { }

    public LoyaltyLedgerEntry(Guid businessId, Guid membershipId, Guid actorId, Guid? orderId, Guid? couponId, Guid? originEntryId, LoyaltyLedgerKind kind, int stampDelta, string? reason, DateTime createdAtUtc, Guid? visitId = null)
    {
        BusinessId = LoyaltyValidation.Id(businessId);
        MembershipId = LoyaltyValidation.Id(membershipId);
        ActorId = LoyaltyValidation.Id(actorId);
        OrderId = LoyaltyValidation.OptionalId(orderId);
        CouponId = LoyaltyValidation.OptionalId(couponId);
        OriginEntryId = LoyaltyValidation.OptionalId(originEntryId);
        VisitId = LoyaltyValidation.OptionalId(visitId);
        Kind = LoyaltyValidation.Defined(kind);
        var validDelta = kind switch
        {
            LoyaltyLedgerKind.StampCredit or LoyaltyLedgerKind.PaperTransferred => stampDelta > 0,
            LoyaltyLedgerKind.StampDebit => stampDelta < 0,
            LoyaltyLedgerKind.Correction => true,
            _ => stampDelta == 0
        };
        if (!validDelta) throw new DomainException("Ledger kind and stamp delta disagree.");
        StampDelta = stampDelta;
        Reason = reason is null ? null : LoyaltyValidation.Text(reason, 2000);
        CreatedAtUtc = LoyaltyValidation.Utc(createdAtUtc);
    }
}
