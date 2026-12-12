using System.Text.Json;
using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Persistance.Loyalty;

public sealed class LoyaltyOrderSnapshot
{
    public Guid BusinessId { get; private set; }
    public Guid OrderId { get; private set; }
    public string PayloadJson { get; private set; } = "";
    private LoyaltyOrderSnapshot() { }
    public LoyaltyOrderSnapshot(Guid businessId, Guid orderId, string payloadJson)
    {
        if (businessId == Guid.Empty || orderId == Guid.Empty)
            throw new DomainException("Order snapshot identifiers are required.");
        using var document = JsonDocument.Parse(payloadJson);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new DomainException("Order snapshot must be an object.");
        BusinessId = businessId;
        OrderId = orderId;
        PayloadJson = payloadJson;
    }
}
