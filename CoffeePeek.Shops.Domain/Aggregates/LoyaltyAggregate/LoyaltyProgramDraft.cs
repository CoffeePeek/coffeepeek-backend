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
    public LoyaltyBenefitKind BenefitKind { get; private set; }
    public int? DiscountPercent { get; private set; }
    public int StampIntervalHours { get; private set; }
    public bool PrintedQrStamps { get; private set; }
    public int? StampValidityDays { get; private set; }
    private LoyaltyProgramDraft() { }
    public LoyaltyProgramDraft(Guid businessId, Guid programId, string name, int threshold,
        Guid[] eligible, Guid[] rewards, Guid[] points, bool discounted, int days, LoyaltyGuestTerms? guest = null)
    {
        guest ??= new();
        BusinessId = LoyaltyValidation.Id(businessId);
        ProgramId = LoyaltyValidation.Id(programId);
        Name = LoyaltyValidation.Text(name, 200);
        Threshold = guest.Threshold(threshold);
        _eligibleDrinkIds = LoyaltyValidation.DrinkIds(eligible);
        _rewardDrinkIds = LoyaltyValidation.DrinkIds(rewards);
        _pointIds = LoyaltyValidation.DrinkIds(points);
        DiscountedAccrual = discounted;
        RewardValidityDays = LoyaltyValidation.Positive(days);
        BenefitKind = guest.BenefitKind;
        DiscountPercent = guest.DiscountPercent;
        StampIntervalHours = guest.StampIntervalHours;
        PrintedQrStamps = guest.PrintedQrStamps;
        StampValidityDays = guest.StampValidityDays;
    }
    public LoyaltyGuestTerms GuestTerms() => new(BenefitKind, DiscountPercent, StampIntervalHours, PrintedQrStamps, StampValidityDays);
    public void Replace(LoyaltyProgramDraft next)
    {
        if (next.BusinessId != BusinessId || next.ProgramId != ProgramId)
            throw new CoffeePeek.Shared.Kernel.Exceptions.DomainException("Draft identity cannot change.");
        Name = next.Name; Threshold = next.Threshold;
        _eligibleDrinkIds = next.EligibleDrinkIds; _rewardDrinkIds = next.RewardDrinkIds;
        _pointIds = next.PointIds; DiscountedAccrual = next.DiscountedAccrual;
        RewardValidityDays = next.RewardValidityDays;
        BenefitKind = next.BenefitKind;
        DiscountPercent = next.DiscountPercent;
        StampIntervalHours = next.StampIntervalHours;
        PrintedQrStamps = next.PrintedQrStamps;
        StampValidityDays = next.StampValidityDays;
    }
}
