namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
public sealed class LoyaltyProgramDraft
{
    public Guid BusinessId { get; private set; }
    public Guid ProgramId { get; private set; }
    public string Name { get; private set; } = "";
    public int Threshold { get; private set; }
    private Guid[] _eligibleDrinkIds = [];
    public Guid[] EligibleDrinkIds => _eligibleDrinkIds.ToArray();
    private Guid[] _rewardDrinkIds = [];
    public Guid[] RewardDrinkIds => _rewardDrinkIds.ToArray();
    private Guid[] _pointIds = [];
    public Guid[] PointIds => _pointIds.ToArray();
    public bool DiscountedAccrual { get; private set; }
    public int RewardValidityDays { get; private set; }
    private LoyaltyProgramDraft() { }
    public LoyaltyProgramDraft(Guid businessId, Guid programId, string name, int threshold,
        Guid[] eligible, Guid[] rewards, Guid[] points, bool discounted, int days)
    {
        BusinessId = LoyaltyValidation.Id(businessId);
        ProgramId = LoyaltyValidation.Id(programId);
        Name = LoyaltyValidation.Text(name, 200);
        Threshold = LoyaltyValidation.Positive(threshold);
        _eligibleDrinkIds = LoyaltyValidation.DrinkIds(eligible);
        _rewardDrinkIds = LoyaltyValidation.DrinkIds(rewards);
        _pointIds = LoyaltyValidation.DrinkIds(points);
        DiscountedAccrual = discounted;
        RewardValidityDays = LoyaltyValidation.Positive(days);
    }
    public void Replace(LoyaltyProgramDraft next)
    {
        if (next.BusinessId != BusinessId || next.ProgramId != ProgramId)
            throw new CoffeePeek.Shared.Kernel.Exceptions.DomainException("Draft identity cannot change.");
        Name = next.Name; Threshold = next.Threshold;
        _eligibleDrinkIds = next.EligibleDrinkIds; _rewardDrinkIds = next.RewardDrinkIds;
        _pointIds = next.PointIds; DiscountedAccrual = next.DiscountedAccrual;
        RewardValidityDays = next.RewardValidityDays;
    }
}
