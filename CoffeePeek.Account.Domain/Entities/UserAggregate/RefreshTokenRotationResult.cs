namespace CoffeePeek.Account.Domain.Entities.UserAggregate;

public sealed record RefreshTokenRotationResult(RefreshTokenRotationStatus Status, RefreshToken? Token = null);
