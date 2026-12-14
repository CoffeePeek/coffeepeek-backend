using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

public sealed class LoyaltyReviewCase
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid BusinessId { get; private set; }
    public Guid OrderId { get; private set; }
    public Guid ActorId { get; private set; }
    public string ReasonCode { get; private set; } = "";
    public DateTime CreatedAtUtc { get; private set; }
    public bool Resolved { get; private set; } = false;

    private LoyaltyReviewCase() { }

    public LoyaltyReviewCase(Guid businessId, Guid orderId, Guid actorId, string reasonCode, DateTime createdAtUtc)
    {
        BusinessId = LoyaltyValidation.Id(businessId);
        OrderId = LoyaltyValidation.Id(orderId);
        ActorId = LoyaltyValidation.Id(actorId);
        ReasonCode = LoyaltyValidation.Text(reasonCode, 64);
        CreatedAtUtc = LoyaltyValidation.Utc(createdAtUtc);
    }
}
