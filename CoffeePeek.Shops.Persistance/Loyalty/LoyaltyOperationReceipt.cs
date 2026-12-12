using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Persistance.Loyalty;

public sealed class LoyaltyOperationReceipt
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid BusinessId { get; private set; }
    public Guid ActorId { get; private set; }
    public Guid RequestId { get; private set; }
    public string Operation { get; private set; } = "";
    public string Fingerprint { get; private set; } = "";
    public string ResponseJson { get; private set; } = "";
    public DateTime CreatedAtUtc { get; private set; }

    private LoyaltyOperationReceipt() { }

    public LoyaltyOperationReceipt(Guid businessId, Guid actorId, Guid requestId, string operation, string fingerprint, string responseJson, DateTime createdAtUtc)
    {
        BusinessId = RequireId(businessId);
        ActorId = RequireId(actorId);
        RequestId = RequireId(requestId);
        Operation = RequireText(operation, 64);
        Fingerprint = RequireText(fingerprint, 64);
        ResponseJson = responseJson;
        CreatedAtUtc = createdAtUtc.Kind == DateTimeKind.Utc ? createdAtUtc : throw new DomainException("UTC timestamp required.");
        ValidatePayload();
    }

    private static Guid RequireId(Guid value) => value != Guid.Empty ? value : throw new DomainException("Identifier required.");
    private static string RequireText(string value, int max) => !string.IsNullOrWhiteSpace(value) && value.Length <= max ? value : throw new DomainException("Invalid receipt text.");

    private void ValidatePayload()
    {
        using var responseJson = System.Text.Json.JsonDocument.Parse(ResponseJson);
        if (responseJson.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object)
            throw new DomainException("A receipt response must be an object.");
        if (Fingerprint.Length != 64 || !Fingerprint.All(Uri.IsHexDigit))
            throw new DomainException("A SHA-256 fingerprint is required.");
    }
}
