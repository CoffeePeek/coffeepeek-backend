using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

namespace CoffeePeek.Shops.Domain.Tests.Aggregates.LoyaltyAggregate;

public sealed class LoyaltyGuestRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Business = Guid.NewGuid();
    private static readonly Guid Program = Guid.NewGuid();

    private static LoyaltyRuleVersion Rule(int threshold, LoyaltyGuestTerms? terms = null, Guid? program = null) =>
        new(Business, program ?? Program, 1, threshold, [Guid.NewGuid()], [Guid.NewGuid()], false, 90, Now, terms);

    private static LoyaltyMembership Card(LoyaltyRuleVersion rule) =>
        new(Business, Program, Guid.NewGuid(), rule.Id, rule.Threshold, Now);

    [Fact]
    public void DefaultsMatchTheApprovedRules()
    {
        var rule = Rule(6);
        Assert.Equal(LoyaltyBenefitKind.FreeDrink, rule.BenefitKind);
        Assert.Equal(3, rule.StampIntervalHours);
        Assert.True(rule.PrintedQrStamps);
        Assert.Null(rule.StampValidityDays);
    }

    [Theory]
    [InlineData(LoyaltyBenefitKind.FreeDrink, 10, 3, null)]
    [InlineData(LoyaltyBenefitKind.DrinkDiscount, null, 3, null)]
    [InlineData(LoyaltyBenefitKind.DrinkDiscount, 0, 3, null)]
    [InlineData(LoyaltyBenefitKind.PermanentDiscount, 100, 3, null)]
    [InlineData((LoyaltyBenefitKind)9, 10, 3, null)]
    [InlineData(LoyaltyBenefitKind.FreeDrink, null, 0, null)]
    [InlineData(LoyaltyBenefitKind.FreeDrink, null, 169, null)]
    [InlineData(LoyaltyBenefitKind.FreeDrink, null, 3, 0)]
    [InlineData(LoyaltyBenefitKind.FreeDrink, null, 3, 3651)]
    public void ContradictoryTermsAreRejected(LoyaltyBenefitKind kind, int? percent, int hours, int? days) =>
        Assert.Throws<DomainException>(() => new LoyaltyGuestTerms(kind, percent, hours, true, days));

    [Fact]
    public void PermanentDiscountHasNoRound() =>
        Assert.Throws<DomainException>(() => Rule(6, new(LoyaltyBenefitKind.PermanentDiscount, 10)));

    [Fact]
    public void FullCardWaitsForTheBenefitAndThenStartsEmpty()
    {
        var card = Card(Rule(2));
        Assert.Throws<DomainException>(card.TakeBenefit);
        card.AddStamp();
        card.AddStamp();
        Assert.Equal(card.Threshold, card.Progress);
        Assert.Throws<DomainException>(card.AddStamp);
        card.TakeBenefit();
        Assert.Equal(0, card.Progress);
        Assert.Equal(3, card.Revision);
    }

    [Fact]
    public void CancelledStampLeavesTheRestOfTheRound()
    {
        var card = Card(Rule(2));
        Assert.Throws<DomainException>(card.RemoveStamp);
        card.AddStamp();
        card.AddStamp();
        card.RemoveStamp();
        Assert.Equal((1, 3L), (card.Progress, card.Revision));
    }

    [Fact]
    public void NewRulesApplyOnlyToAnEmptyCardOfTheSameProgram()
    {
        var card = Card(Rule(2));
        var next = Rule(4);
        card.AddStamp();
        Assert.Throws<DomainException>(() => card.StartRound(next));
        card.ClearStamps();
        Assert.Throws<DomainException>(() => card.StartRound(Rule(4, program: Guid.NewGuid())));
        card.StartRound(next);
        Assert.Equal((next.Id, 4), (card.RuleVersionId, card.Threshold));
    }

    [Theory]
    [InlineData(LoyaltyQrKind.Phone, false)]
    [InlineData(LoyaltyQrKind.Printed, true)]
    public void OnlyPhoneQrKnowsWhoShowedIt(LoyaltyQrKind qr, bool shown) =>
        Assert.Throws<DomainException>(() => new LoyaltyVisit(Card(Rule(2)), Guid.NewGuid(), Guid.NewGuid(), qr,
            shown ? Guid.NewGuid() : null, LoyaltyVisitResult.Stamp, Now));
}
