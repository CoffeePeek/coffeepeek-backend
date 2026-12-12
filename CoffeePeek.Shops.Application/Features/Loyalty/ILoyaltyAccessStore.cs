namespace CoffeePeek.Shops.Application.Features.Loyalty;
public interface ILoyaltyAccessStore
{
    Task<LoyaltyInvitationDto> InviteAsync(InviteLoyaltyStaffCommand command, CancellationToken ct);
    Task<LoyaltyGrantDto> AcceptAsync(AcceptLoyaltyInvitationCommand command, CancellationToken ct);
    Task<LoyaltyGrantDto> RevokeAsync(RevokeLoyaltyGrantCommand command, CancellationToken ct);
    Task<LoyaltyStaffAccessDto> GetStaffAsync(Guid actor, Guid businessId, CancellationToken ct);
    Task<LoyaltyWorkPoint[]> GetWorkAccessAsync(Guid actor, CancellationToken ct);
}
