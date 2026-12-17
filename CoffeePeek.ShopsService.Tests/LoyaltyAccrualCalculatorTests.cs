using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;

namespace CoffeePeek.ShopsService.Tests;

public sealed class LoyaltyAccrualCalculatorTests
{
    private readonly Guid point = Guid.NewGuid();
    private readonly Guid drink = Guid.NewGuid();
    private readonly Guid line = Guid.NewGuid();
    private LoyaltyResolvedPresentationDto Data(int balance = 5) =>
        new(Guid.NewGuid(), Guid.NewGuid(), point, "Accrual", balance, new(Guid.NewGuid(), 1, 6, [drink], [drink], [point], false, 90),
            null, [], true, DateTime.UnixEpoch, DateTime.UnixEpoch.AddMinutes(1));

    [Theory]
    [InlineData(2, true, 1, 1, 0)]
    [InlineData(1, false, 1, 1, 0)]
    [InlineData(3, false, 3, 1, 2)]
    [InlineData(3, true, 2, 1, 1)]
    [InlineData(8, true, 7, 2, 0)]
    public void ApprovedExamples(int quantity, bool gift, int stamps, int rewards, int progress)
    {
        var plan = LoyaltyAccrualCalculator.Calculate(Data(), [new(line, drink, quantity)], gift ? line : null, new());
        var normalized = Assert.Single(plan.NormalizedLines);
        Assert.Equal(stamps, normalized.StampUnits);
        Assert.Equal(stamps, normalized.PaidUnits);
        Assert.Equal(gift ? 1 : 0, normalized.FreeUnits);
        Assert.Equal(rewards, plan.RewardRulesByCycle.Count);
        Assert.Equal(gift ? 1 : (int?)null, plan.AppliedCycle);
        Assert.Equal(progress, plan.CardAfter.Progress);
    }

    [Fact]
    public void FreeDrinkCannotEarnItselfOrBeReplacedWithAnUnsupportedDrink()
    {
        var data = Data();
        Assert.Throws<ConflictException>(() => LoyaltyAccrualCalculator.Calculate(data, [new(line, drink, 1)], line, new()));
        Assert.Throws<ConflictException>(() => LoyaltyAccrualCalculator.Calculate(data,
            [new(Guid.NewGuid(), drink, 1), new(line, Guid.NewGuid(), 1)], line, new()));
    }

    [Fact]
    public void ALineCanStraddleRuleVersionsAndEachPaidUnitIsCountedAtMostOnce()
    {
        var data = Data();
        var other = Guid.NewGuid();
        var next = data.Rule with { RuleVersionId = Guid.NewGuid(), EligibleDrinkIds = [other], RewardDrinkIds = [other], Threshold = 8 };
        var plan = LoyaltyAccrualCalculator.Calculate(data with { NextRule = next },
            [new(line, drink, 3), new(Guid.NewGuid(), other, 10)], null, new());
        Assert.Equal([1, 10], plan.NormalizedLines.Select(x => x.StampUnits).ToArray());
        Assert.Equal(data.Rule.RuleVersionId, plan.RewardRulesByCycle[1]);
        Assert.Equal(next.RuleVersionId, plan.RewardRulesByCycle[2]);
        Assert.Equal(new LoyaltyCardAfterDto(next.RuleVersionId, 2, 8), plan.CardAfter);
    }

    [Fact]
    public void BadIdentitiesLimitsAndWrongPresentationPurposeFailBeforeCalculation()
    {
        var l = new LoyaltyBasketLine(line, drink, 1);
        Assert.Throws<ValidationException>(() => LoyaltyAccrualCalculator.Calculate(Data(), [l, l], null, new()));
        Assert.Throws<ValidationException>(() => LoyaltyAccrualCalculator.Calculate(Data(), [l], Guid.NewGuid(), new()));
        Assert.Throws<ValidationException>(() => LoyaltyAccrualCalculator.Calculate(Data(), [l with { Quantity = int.MaxValue }], null, new()));
        Assert.Throws<ValidationException>(() => LoyaltyAccrualCalculator.Calculate(Data(), [l with { Quantity = 0 }], null, new()));
        Assert.Throws<ValidationException>(() => LoyaltyAccrualCalculator.Calculate(Data(), [l], null, new(MaxLines: 0)));
        Assert.Throws<ValidationException>(() => LoyaltyAccrualCalculator.Calculate(Data() with { Purpose = "Redeem" }, [l], null, new()));
    }
}
