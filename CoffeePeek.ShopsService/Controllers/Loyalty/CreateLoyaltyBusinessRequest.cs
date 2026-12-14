namespace CoffeePeek.ShopsService.Controllers.Loyalty;
/// <summary>Input for the Loyalty program operation. The actor is always server-authenticated.</summary>
public sealed record CreateLoyaltyBusinessRequest(Guid RequestId, string Title, Guid[] ShopIds);
