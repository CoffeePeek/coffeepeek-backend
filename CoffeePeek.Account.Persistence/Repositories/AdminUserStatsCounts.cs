namespace CoffeePeek.Account.Persistence.Repositories;

internal sealed record AdminUserStatsCounts(
    int Total, int Deleted, int Blocked, int RegisteredToday,
    int D1Eligible, int D1Returned, int D7Eligible, int D7Returned,
    int D30Eligible, int D30Returned, int AfterRegistrationEligible, int AfterRegistrationReturned);
