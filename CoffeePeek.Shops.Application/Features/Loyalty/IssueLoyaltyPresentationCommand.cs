namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record IssueLoyaltyPresentationCommand(Guid ActorId, Guid RequestId, Guid MembershipId, string Purpose, Guid? CouponId);
