namespace CoffeePeek.Shops.Application.Features.Loyalty;

public sealed record AnswerLoyaltyWorkInvitationCommand(Guid ActorId, Guid InvitationId, bool Accept);
