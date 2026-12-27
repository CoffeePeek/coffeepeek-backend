namespace CoffeePeek.Contract.Events.Shops;

/// <summary>The author deleted a check-in, so a streak reminder cancelled by it may be needed again.</summary>
public sealed record UserCheckInRemoved(Guid UserId);
