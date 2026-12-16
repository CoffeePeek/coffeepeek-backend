using CoffeePeek.Shared.Kernel.Response;

namespace CoffeePeek.Shops.Application.Features.Loyalty;

public static class LoyaltyPresentationHandler
{
    public static async Task<Response<LoyaltyCheckinDto>> Handle(LoyaltyCheckinCommand request,
        ILoyaltyPresentationStore store, CancellationToken ct) =>
        Response<LoyaltyCheckinDto>.Success(await store.CheckinAsync(request, ct));

    public static async Task<Response<LoyaltyPresentationDto>> Handle(IssueLoyaltyPresentationCommand request,
        ILoyaltyPresentationStore store, CancellationToken ct) =>
        Response<LoyaltyPresentationDto>.Success(await store.IssueAsync(request, ct));

    public static async Task<Response<LoyaltyResolvedPresentationDto>> Handle(ResolveLoyaltyPresentationQuery request,
        ILoyaltyPresentationStore store, CancellationToken ct) =>
        Response<LoyaltyResolvedPresentationDto>.Success(await store.ResolveAsync(request, ct));

    public static async Task<Response<LoyaltyOrderOutcomeDto>> Handle(GetLoyaltyOrderQuery request,
        ILoyaltyPresentationStore store, CancellationToken ct) =>
        Response<LoyaltyOrderOutcomeDto>.Success(await store.OutcomeAsync(request, ct));
}
