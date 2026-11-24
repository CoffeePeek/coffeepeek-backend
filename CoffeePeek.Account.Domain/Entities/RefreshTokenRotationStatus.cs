namespace CoffeePeek.Account.Domain.Entities;

public enum RefreshTokenRotationStatus
{
    Success,
    Replayed,
    Invalid,
    Expired,
    Reused
}
