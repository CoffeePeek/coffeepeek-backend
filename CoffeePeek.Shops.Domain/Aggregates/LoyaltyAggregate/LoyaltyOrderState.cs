namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

public enum LoyaltyOrderState
{
    Reserved = 0,
    Committed = 1,
    Cancelled = 2,
    Expired = 3,
    ReviewRequired = 4,
}
