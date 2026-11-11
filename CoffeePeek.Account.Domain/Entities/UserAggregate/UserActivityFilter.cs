namespace CoffeePeek.Account.Domain.Entities.UserAggregate;

public enum UserActivityFilter
{
    Last24Hours = 1,
    Last7Days,
    Last30Days,
    OlderThan30Days,
    Unknown
}
