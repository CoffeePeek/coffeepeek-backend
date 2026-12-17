using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;

namespace CoffeePeek.ShopsService.Tests;

public sealed class LoyaltyCouponCalculatorTests
{
    private readonly Guid point = Guid.NewGuid();
    private readonly Guid drink = Guid.NewGuid();
    private readonly Guid member = Guid.NewGuid();
    private readonly LoyaltyCouponSelection selection = new(Guid.NewGuid(), Guid.NewGuid());

    private LoyaltyResolvedPresentationDto Data(decimal? percent, bool countDiscounted)
    {
        var coupon = new LoyaltyWalletCouponDto(selection.CouponId, member, "Campaign", Guid.NewGuid(), [drink],
            percent, DateTime.UnixEpoch.AddDays(1), "Available", true);
        return new(member, Guid.NewGuid(), point, "Redeem", 5,
            new(Guid.NewGuid(), 1, 6, [drink], [drink], [point], countDiscounted, 90),
            null, [coupon], true, DateTime.UnixEpoch, DateTime.UnixEpoch.AddMinutes(1));
    }

    [Theory]
    [InlineData(null, false, 1, 1)]
    [InlineData(null, true, 1, 1)]
    [InlineData(100, false, 1, 1)]
    [InlineData(100, true, 1, 1)]
    [InlineData(20, false, 0, 1)]
    [InlineData(20, true, 0, 2)]
    public void OneBenefitUnitAndIndependentPaidAccrual(int? percent, bool countDiscounted, int free, int stamps)
    {
        var data = Data(percent, countDiscounted);
        var plan = LoyaltyAccrualCalculator.Calculate(data, [new(selection.LineId, drink, 2), new(Guid.NewGuid(), drink, 1)],
            null, new(), selection);
        var first = plan.NormalizedLines[0];
        Assert.Equal(free, first.FreeUnits);
        Assert.Equal(2 - free, first.PaidUnits);
        Assert.Equal(1 - free, first.DiscountedUnits);
        Assert.Equal((decimal?)percent, first.DiscountPercent);
        Assert.Equal(stamps, first.StampUnits);
        Assert.Equal(1, plan.NormalizedLines[1].StampUnits);
        Assert.Null(plan.NormalizedLines[1].DiscountPercent);
        Assert.Equal(stamps, plan.CardAfter.Progress);
        Assert.Single(plan.RewardRulesByCycle);
        Assert.Null(plan.AppliedCycle);
    }

    [Fact]
    public void FractionalPercentIsNotRoundedAndLineStartsWithTheDiscountedUnit()
    {
        var data = Data(99.95m, true);
        var next = data.Rule with { RuleVersionId = Guid.NewGuid(), Threshold = 8, DiscountedAccrual = false };
        var plan = LoyaltyAccrualCalculator.Calculate(data with { NextRule = next }, [new(selection.LineId, drink, 3)],
            null, new(), selection);
        Assert.Equal(99.95m, Assert.Single(plan.NormalizedLines).DiscountPercent);
        Assert.Equal(new LoyaltyCardAfterDto(next.RuleVersionId, 2, 8), plan.CardAfter);
        var other = LoyaltyAccrualCalculator.Calculate(data with { NextRule = next },
            [new(Guid.NewGuid(), drink, 1), new(selection.LineId, drink, 3)], null, new(), selection);
        Assert.Equal(2, other.NormalizedLines[1].StampUnits);
    }

    [Fact]
    public void CrossMemberOrWrongCouponQrAndStackedBenefitsAreRejected()
    {
        var data = Data(null, false);
        var line = new LoyaltyBasketLine(selection.LineId, drink, 1);
        Assert.Throws<ValidationException>(() => LoyaltyAccrualCalculator.Calculate(data, [line], line.LineId, new(), selection));
        Assert.Throws<ValidationException>(() => LoyaltyAccrualCalculator.Calculate(data, [line], null, new(),
            selection with { CouponId = Guid.NewGuid() }));
        Assert.Throws<ValidationException>(() => LoyaltyAccrualCalculator.Calculate(data with { MembershipId = Guid.NewGuid() },
            [line], null, new(), selection));
        Assert.Throws<ValidationException>(() => LoyaltyAccrualCalculator.Calculate(data with { Purpose = "Accrual" },
            [line], null, new(), selection));
        Assert.Throws<ConflictException>(() => LoyaltyAccrualCalculator.Calculate(data,
            [line with { DrinkDefinitionId = Guid.NewGuid() }], null, new(), selection));
    }
}
