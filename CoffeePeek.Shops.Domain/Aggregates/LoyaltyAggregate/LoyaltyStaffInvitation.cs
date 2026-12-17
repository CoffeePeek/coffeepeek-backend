using CoffeePeek.Shared.Kernel.Exceptions;
namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

public sealed class LoyaltyStaffInvitation
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid BusinessId { get; private set; }
    public Guid RecipientUserId { get; private set; }
    public Guid CreatorUserId { get; private set; }
    public Guid RequestId { get; private set; }
    public string Fingerprint { get; private set; } = "";
    public string TokenHash { get; private set; } = "";
    public string ProtectedToken { get; private set; } = "";
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public DateTime? AcceptedAtUtc { get; private set; }
    public DateTime? CancelledAtUtc { get; private set; }
    public Guid? AcceptRequestId { get; private set; }
    private LoyaltyStaffInvitation() { }

    public LoyaltyStaffInvitation(Guid businessId, Guid recipient, Guid creator, Guid requestId,
        string fingerprint, string tokenHash, string protectedToken, DateTime now, DateTime expires)
    {
        BusinessId = LoyaltyValidation.Id(businessId);
        RecipientUserId = LoyaltyValidation.Id(recipient);
        CreatorUserId = LoyaltyValidation.Id(creator);
        RequestId = LoyaltyValidation.Id(requestId);
        Fingerprint = LoyaltyValidation.Text(fingerprint, 64);
        TokenHash = LoyaltyValidation.Text(tokenHash, 64);
        ProtectedToken = LoyaltyValidation.Text(protectedToken, 4096);
        CreatedAtUtc = LoyaltyValidation.Utc(now);
        ExpiresAtUtc = LoyaltyValidation.Utc(expires);
        if (expires <= now || expires > now.AddDays(7))
            throw new DomainException("Invitation validity must be positive and at most seven days.");
    }

    public void Cancel(DateTime now)
    {
        if (AcceptedAtUtc.HasValue) throw new ConflictException("Accepted invitation cannot be cancelled.");
        CancelledAtUtc ??= LoyaltyValidation.Utc(now);
        ProtectedToken = "";
    }

    public void Accept(Guid recipient, Guid requestId, DateTime now)
    {
        if (LoyaltyValidation.Id(recipient) != RecipientUserId)
            throw new DomainException("Invitation recipient mismatch.");
        if (LoyaltyValidation.Utc(now) >= ExpiresAtUtc || AcceptedAtUtc.HasValue || CancelledAtUtc.HasValue)
            throw new ConflictException("Invitation is no longer available.");
        AcceptRequestId = LoyaltyValidation.Id(requestId);
        AcceptedAtUtc = now;
        ProtectedToken = "";
    }
}
