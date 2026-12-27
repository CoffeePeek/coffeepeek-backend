namespace CoffeePeek.Shops.Application.Features.Loyalty;

public interface ILoyaltyBaristaStore
{
    Task<LoyaltyBaristaDto[]> ListAsync(GetLoyaltyBaristasQuery query, CancellationToken ct);
    Task<LoyaltyBaristaDto> AddAsync(AddLoyaltyBaristaCommand command, CancellationToken ct);
    Task<LoyaltyBaristaDto[]> RemoveAsync(RemoveLoyaltyBaristaCommand command, CancellationToken ct);
    Task<LoyaltyWorkInvitationDto[]> InvitationsAsync(GetLoyaltyWorkInvitationsQuery query, CancellationToken ct);
    Task<LoyaltyWorkInvitationDto[]> AnswerAsync(AnswerLoyaltyWorkInvitationCommand command, CancellationToken ct);
}
