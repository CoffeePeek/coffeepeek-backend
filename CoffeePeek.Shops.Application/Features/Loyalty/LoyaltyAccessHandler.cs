using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Abstractions;
namespace CoffeePeek.Shops.Application.Features.Loyalty;

public static class LoyaltyAccessHandler
{
    public static async Task<Response<LoyaltyInvitationDto>> Handle(InviteLoyaltyStaffCommand command,
        ILoyaltyAccessStore store, CancellationToken ct) =>
        Response<LoyaltyInvitationDto>.Success(await store.InviteAsync(command, ct));
    public static async Task<Response<LoyaltyGrantDto>> Handle(AcceptLoyaltyInvitationCommand command,
        ILoyaltyAccessStore store, CancellationToken ct) =>
        Response<LoyaltyGrantDto>.Success(await store.AcceptAsync(command, ct));
    public static async Task<Response<LoyaltyGrantDto>> Handle(RevokeLoyaltyGrantCommand command,
        ILoyaltyAccessStore store, CancellationToken ct) =>
        Response<LoyaltyGrantDto>.Success(await store.RevokeAsync(command, ct));
    public static async Task<Response<LoyaltyStaffAccessDto>> Handle(GetLoyaltyStaffQuery query,
        ILoyaltyAccessStore store, CancellationToken ct) =>
        Response<LoyaltyStaffAccessDto>.Success(await store.GetStaffAsync(query.ActorId, query.BusinessId, ct));
    public static async Task<Response<LoyaltyWorkPoint[]>> Handle(GetLoyaltyWorkAccessQuery query,
        ILoyaltyAccessStore store, CancellationToken ct) =>
        Response<LoyaltyWorkPoint[]>.Success(await store.GetWorkAccessAsync(query.ActorId, ct));
}
