using System.Text.Json;
using System.Text.Json.Serialization;
using CoffeePeek.Shops.Application.Features.Loyalty;

namespace CoffeePeek.ShopsService.Controllers.Loyalty;

/// <summary>Only the selected basket and benefit; identity comes from the gateway and the POS owns pricing.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LoyaltyQuoteRequest(Guid RequestId, Guid ClientOrderId, string PresentationToken,
    Guid PointId, LoyaltyQuoteLineRequest[] Lines, LoyaltyQuoteBenefitRequest SelectedBenefit)
{
    internal LoyaltyQuoteInput? ToInput(Guid actor)
    {
        if (RequestId == Guid.Empty || ClientOrderId == Guid.Empty || PointId == Guid.Empty ||
            PresentationToken is not { Length: 64 } || Lines is null || Lines.Any(x => x is null) ||
            SelectedBenefit is null || !SelectedBenefit.TryRead(out var gift, out var coupon))
            return null;

        return new(actor, RequestId, ClientOrderId, PresentationToken, PointId,
            Lines.Select(x => new LoyaltyBasketLine(x.LineId, x.DrinkDefinitionId, x.Quantity)).ToArray(), gift, coupon);
    }

    /// <inheritdoc />
    public override string ToString() => nameof(LoyaltyQuoteRequest);
}

/// <summary>The selected menu definition and number of units. No client-supplied prices.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LoyaltyQuoteLineRequest(Guid LineId, Guid DrinkDefinitionId,
    [property: JsonNumberHandling(JsonNumberHandling.Strict)] int Quantity);

/// <summary>Case-sensitive discriminator; irrelevant fields are prohibited, including explicit null.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LoyaltyQuoteBenefitRequest(string Kind, JsonElement CouponId, JsonElement LineId)
{
    internal bool TryRead(out Guid? gift, out LoyaltyCouponSelection? coupon)
    {
        gift = null;
        coupon = null;
        var noCoupon = CouponId.ValueKind == JsonValueKind.Undefined;
        if (Kind == "None") return noCoupon && LineId.ValueKind == JsonValueKind.Undefined;
        if (!TryId(LineId, out var line)) return false;
        if (Kind == "EarnedReward" && noCoupon) { gift = line; return true; }
        if (Kind != "ExistingCoupon" || !TryId(CouponId, out var couponId)) return false;
        coupon = new(couponId, line);
        return true;
    }

    private static bool TryId(JsonElement value, out Guid id)
    {
        id = default;
        return value.ValueKind == JsonValueKind.String && value.TryGetGuid(out id) && id != Guid.Empty;
    }
}
