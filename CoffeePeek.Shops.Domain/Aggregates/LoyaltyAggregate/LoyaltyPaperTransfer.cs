using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

public sealed class LoyaltyPaperTransfer
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid BusinessId { get; private set; }
    public Guid MembershipId { get; private set; }
    public Guid ActorId { get; private set; }
    public int VerifiedStampCount { get; private set; }
    public string Reason { get; private set; } = "";
    public DateTime CreatedAtUtc { get; private set; }

    private LoyaltyPaperTransfer() { }

    public LoyaltyPaperTransfer(Guid businessId, Guid membershipId, Guid actorId, int verifiedStampCount, string reason, DateTime createdAtUtc)
    {
        BusinessId = LoyaltyValidation.Id(businessId);
        MembershipId = LoyaltyValidation.Id(membershipId);
        ActorId = LoyaltyValidation.Id(actorId);
        VerifiedStampCount = LoyaltyValidation.Positive(verifiedStampCount);
        Reason = LoyaltyValidation.Text(reason, 2000);
        CreatedAtUtc = LoyaltyValidation.Utc(createdAtUtc);
    }
}
