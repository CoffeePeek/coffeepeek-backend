using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

public sealed class LoyaltyRuleVersion
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid BusinessId { get; private set; }
    public Guid ProgramId { get; private set; }
    public int Number { get; private set; }
    public int Threshold { get; private set; }
    private Guid[] _eligibleDrinkIds = [];
    public Guid[] EligibleDrinkIds => _eligibleDrinkIds.ToArray();
    private Guid[] _rewardDrinkIds = [];
    public Guid[] RewardDrinkIds => _rewardDrinkIds.ToArray();
    public bool DiscountedAccrual { get; private set; }
    public int RewardValidityDays { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    private LoyaltyRuleVersion() { }

    public LoyaltyRuleVersion(Guid businessId, Guid programId, int number, int threshold, Guid[] eligibleDrinkIds, Guid[] rewardDrinkIds, bool discountedAccrual, int rewardValidityDays, DateTime createdAtUtc)
    {
        BusinessId = LoyaltyValidation.Id(businessId);
        ProgramId = LoyaltyValidation.Id(programId);
        Number = LoyaltyValidation.Positive(number);
        Threshold = LoyaltyValidation.Positive(threshold);
        _eligibleDrinkIds = LoyaltyValidation.DrinkIds(eligibleDrinkIds);
        _rewardDrinkIds = LoyaltyValidation.DrinkIds(rewardDrinkIds);
        DiscountedAccrual = discountedAccrual;
        RewardValidityDays = LoyaltyValidation.Positive(rewardValidityDays);
        CreatedAtUtc = LoyaltyValidation.Utc(createdAtUtc);
    }
}
