namespace CoffeePeek.ShopsService.Controllers.Loyalty;
/// <summary>Input for the Loyalty program operation. The actor is always server-authenticated.</summary>
public sealed record LoyaltyRevisionRequest(Guid BusinessId, Guid RequestId, long ExpectedRevision);
