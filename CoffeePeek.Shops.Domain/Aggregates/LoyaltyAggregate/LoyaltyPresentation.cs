using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

/// <summary>Temporary capability. Neither issuing nor scanning a presentation reserves a card.</summary>
public sealed class LoyaltyPresentation
{
    public Guid Id { get; private set; }
    public Guid BusinessId { get; private set; }
    public Guid MembershipId { get; private set; }
    public Guid UserId { get; private set; }
    public Guid RuleVersionId { get; private set; }
    public long MembershipRevision { get; private set; }
    public Guid RequestId { get; private set; }
    public Guid? CouponId { get; private set; }
    public string Purpose { get; private set; } = "";
    public string TokenHash { get; private set; } = "";
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }
    public Guid? OrderId { get; private set; }

    private LoyaltyPresentation() { }

    public LoyaltyPresentation(Guid id, LoyaltyMembership member, Guid request, string purpose, Guid? coupon, string hash, DateTime now)
    {
        ValidatePurpose(purpose, coupon);
        Id = LoyaltyValidation.Id(id);
        BusinessId = member.BusinessId;
        MembershipId = member.Id;
        UserId = member.UserId;
        RuleVersionId = member.RuleVersionId;
        MembershipRevision = member.Revision;
        RequestId = LoyaltyValidation.Id(request);
        Purpose = purpose;
        CouponId = coupon;
        TokenHash = hash is { Length: 64 } && hash.All(Uri.IsHexDigit) ? hash : throw Invalid();
        CreatedAtUtc = LoyaltyValidation.Utc(now);
        ExpiresAtUtc = CreatedAtUtc.AddSeconds(60);
    }

    public static void ValidatePurpose(string purpose, Guid? coupon)
    {
        if (purpose == "Accrual" && coupon is null || purpose == "Redeem" && coupon.HasValue && coupon != Guid.Empty) return;
        throw Invalid();
    }

    public void RequireLive(LoyaltyMembership member, DateTime now)
    {
        if (OrderId.HasValue || RevokedAtUtc.HasValue || now >= ExpiresAtUtc || member.Id != MembershipId ||
            member.UserId != UserId || member.BusinessId != BusinessId || member.Revision != MembershipRevision ||
            member.RuleVersionId != RuleVersionId) throw Invalid();
    }

    public static ValidationException Invalid() => new("Presentation is invalid or no longer active.", "INVALID_PRESENTATION");
}
