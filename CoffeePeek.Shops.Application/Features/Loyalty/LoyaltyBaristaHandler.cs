using CoffeePeek.Shared.Kernel.Response;
using Wolverine.Attributes;

namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>The store owns the transaction, so the middleware must not open another one.</summary>
[NonTransactional]
public static class LoyaltyBaristaHandler
{
    public static async Task<Response<LoyaltyBaristaDto[]>> Handle(GetLoyaltyBaristasQuery request,
        ILoyaltyBaristaStore store, CancellationToken ct) =>
        Response<LoyaltyBaristaDto[]>.Success(await store.ListAsync(request, ct));

    public static async Task<Response<LoyaltyBaristaDto>> Handle(AddLoyaltyBaristaCommand request,
        ILoyaltyBaristaStore store, CancellationToken ct) =>
        Response<LoyaltyBaristaDto>.Success(await store.AddAsync(request, ct));

    public static async Task<Response<LoyaltyBaristaDto[]>> Handle(RemoveLoyaltyBaristaCommand request,
        ILoyaltyBaristaStore store, CancellationToken ct) =>
        Response<LoyaltyBaristaDto[]>.Success(await store.RemoveAsync(request, ct));

    public static async Task<Response<LoyaltyWorkInvitationDto[]>> Handle(GetLoyaltyWorkInvitationsQuery request,
        ILoyaltyBaristaStore store, CancellationToken ct) =>
        Response<LoyaltyWorkInvitationDto[]>.Success(await store.InvitationsAsync(request, ct));

    public static async Task<Response<LoyaltyWorkInvitationDto[]>> Handle(AnswerLoyaltyWorkInvitationCommand request,
        ILoyaltyBaristaStore store, CancellationToken ct) =>
        Response<LoyaltyWorkInvitationDto[]>.Success(await store.AnswerAsync(request, ct));
}
