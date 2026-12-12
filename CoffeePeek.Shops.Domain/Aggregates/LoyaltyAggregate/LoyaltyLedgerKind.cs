namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

public enum LoyaltyLedgerKind
{
    StampCredit = 0,
    StampDebit = 1,
    RewardIssued = 2,
    CouponRedeemed = 3,
    CouponRestored = 4,
    PaperTransferred = 5,
    Correction = 6,
}
