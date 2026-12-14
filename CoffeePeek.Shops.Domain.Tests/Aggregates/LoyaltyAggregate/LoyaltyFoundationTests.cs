using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

namespace CoffeePeek.Shops.Domain.Tests.Aggregates.LoyaltyAggregate;

public sealed class LoyaltyFoundationTests
{
    private static readonly DateTime Now = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);
    private static Guid Id() => Guid.NewGuid();

    [Fact]
    public void RuleVersionCopiesDrinkSetsAndDoesNotExposeMutableState()
    {
        var drink = Id();
        var eligible = new[] { drink, drink };
        var rule = new LoyaltyRuleVersion(Id(), Id(), 1, 6, eligible, [drink], false, 90, Now);
        eligible[0] = Id();
        var read = rule.EligibleDrinkIds;
        read[0] = Id();
        Assert.Equal(new[] { drink }, rule.EligibleDrinkIds);
        Assert.False(rule.DiscountedAccrual);
        Assert.Equal(90, rule.RewardValidityDays);
    }

    [Theory]
    [InlineData(0, 90)]
    [InlineData(6, 0)]
    [InlineData(-1, 90)]
    public void RuleRejectsInvalidBusinessQuantities(int threshold, int days) =>
        Assert.Throws<DomainException>(() => new LoyaltyRuleVersion(Id(), Id(), 1, threshold, [Id()], [Id()], false, days, Now));

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(101)]
    public void PercentCampaignRequiresRealDiscount(int? percent) =>
        Assert.Throws<DomainException>(() => new LoyaltyCampaign(Id(), Id(), "Offer", LoyaltyCampaignKind.Percent, percent, [Id()], 10, Now.AddDays(1), Now));

    [Fact]
    public void GiftCampaignCannotAlsoSpecifyPercent() =>
        Assert.Throws<DomainException>(() => new LoyaltyCampaign(Id(), Id(), "Gift", LoyaltyCampaignKind.Gift, 20, [Id()], 10, Now.AddDays(1), Now));

    [Fact]
    public void CouponMustHaveExactlyOneOrigin()
    {
        Assert.Throws<DomainException>(() => Coupon(null, null, null, null));
        Assert.Throws<DomainException>(() => Coupon(Id(), Id(), 1, null));
        Assert.Throws<DomainException>(() => Coupon(Id(), null, -1, null));
        Assert.Throws<DomainException>(() => Coupon(null, Id(), null, null));
        Assert.Throws<DomainException>(() => Coupon(null, Id(), 1, 10));
    }

    [Fact]
    public void RewardOriginAndExpiryAreRetainedWithoutMutableDrinkArray()
    {
        var order = Id();
        var coupon = Coupon(null, order, 2, null);
        Assert.Equal(order, coupon.SourceOrderId);
        Assert.Equal(2, coupon.SourceCycle);
        Assert.Equal(Now.AddDays(90), coupon.ExpiresAtUtc);
        Assert.Equal(LoyaltyCouponStatus.Available, coupon.Status);
    }

    [Theory]
    [InlineData(LoyaltyLedgerKind.StampCredit, 0)]
    [InlineData(LoyaltyLedgerKind.StampDebit, 1)]
    [InlineData(LoyaltyLedgerKind.CouponRedeemed, 1)]
    [InlineData(LoyaltyLedgerKind.PaperTransferred, -1)]
    public void LedgerRejectsInconsistentStampDirection(LoyaltyLedgerKind kind, int delta) =>
        Assert.Throws<DomainException>(() => new LoyaltyLedgerEntry(Id(), Id(), Id(), null, null, null, kind, delta, null, Now));

    [Fact]
    public void LocalOrExpiredTimestampCannotCreateLiveOrder()
    {
        Assert.Throws<DomainException>(() => new LoyaltyOrder(Id(), Id(), Id(), Id(), Id(), new string('a',64), Now, Now));
        Assert.Throws<DomainException>(() => new LoyaltyOrder(Id(), Id(), Id(), Id(), Id(), new string('a',64), DateTime.SpecifyKind(Now.AddMinutes(5), DateTimeKind.Unspecified), Now));
    }

    private static LoyaltyCoupon Coupon(Guid? campaign, Guid? order, int? cycle, decimal? percent) =>
        new(Id(), Id(), Id(), campaign, order, cycle, [Id()], percent, Now.AddDays(90), Now);
}
