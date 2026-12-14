using CoffeePeek.Shared.Kernel.Response;
namespace CoffeePeek.Shops.Application.Features.Loyalty;
public static class LoyaltyProgramHandler
{
    public static async Task<Response<LoyaltyBusinessDto>> Handle(CreateLoyaltyBusinessCommand request, ILoyaltyProgramWriter store, CancellationToken ct) =>
        Response<LoyaltyBusinessDto>.Success(await store.CreateBusinessAsync(request, ct));
    public static async Task<Response<LoyaltyOwnerProgramDto>> Handle(CreateLoyaltyProgramCommand request, ILoyaltyProgramWriter store, CancellationToken ct) =>
        Response<LoyaltyOwnerProgramDto>.Success(await store.CreateProgramAsync(request, ct));
    public static async Task<Response<LoyaltyOwnerProgramDto>> Handle(SaveLoyaltyProgramDraftCommand request, ILoyaltyProgramWriter store, CancellationToken ct) =>
        Response<LoyaltyOwnerProgramDto>.Success(await store.SaveDraftAsync(request, ct));
    public static async Task<Response<LoyaltyOwnerProgramDto>> Handle(PublishLoyaltyProgramCommand request, ILoyaltyProgramWriter store, CancellationToken ct) =>
        Response<LoyaltyOwnerProgramDto>.Success(await store.PublishProgramAsync(request, ct));
    public static async Task<Response<LoyaltyOwnerProgramDto>> Handle(PauseLoyaltyProgramCommand request, ILoyaltyProgramWriter store, CancellationToken ct) =>
        Response<LoyaltyOwnerProgramDto>.Success(await store.PauseProgramAsync(request, ct));
    public static async Task<Response<LoyaltyCampaignDto>> Handle(CreateLoyaltyCampaignCommand request, ILoyaltyProgramWriter store, CancellationToken ct) =>
        Response<LoyaltyCampaignDto>.Success(await store.CreateCampaignAsync(request, ct));
    public static async Task<Response<LoyaltyCampaignDto>> Handle(EditLoyaltyCampaignCommand request, ILoyaltyProgramWriter store, CancellationToken ct) =>
        Response<LoyaltyCampaignDto>.Success(await store.EditCampaignAsync(request, ct));
    public static async Task<Response<LoyaltyCampaignDto>> Handle(PublishLoyaltyCampaignCommand request, ILoyaltyProgramWriter store, CancellationToken ct) =>
        Response<LoyaltyCampaignDto>.Success(await store.PublishCampaignAsync(request, ct));
    public static async Task<Response<LoyaltyCampaignDto>> Handle(StopLoyaltyCampaignCommand request, ILoyaltyProgramWriter store, CancellationToken ct) =>
        Response<LoyaltyCampaignDto>.Success(await store.StopCampaignAsync(request, ct));
    public static async Task<Response<LoyaltyClaimedCouponDto>> Handle(ClaimLoyaltyCampaignCommand request, ILoyaltyProgramWriter store, CancellationToken ct) =>
        Response<LoyaltyClaimedCouponDto>.Success(await store.ClaimAsync(request, ct));
    public static async Task<Response<LoyaltyCardDto>> Handle(JoinLoyaltyProgramCommand request, ILoyaltyProgramWriter store, CancellationToken ct) =>
        Response<LoyaltyCardDto>.Success(await store.JoinAsync(request, ct));
    public static async Task<Response<LoyaltyPublicProgramDto>> Handle(GetPublicLoyaltyProgramQuery request, ILoyaltyProgramReader store, CancellationToken ct) =>
        Response<LoyaltyPublicProgramDto>.Success(await store.GetPublicAsync(request, ct));
    public static async Task<Response<LoyaltyOwnerProgramDto>> Handle(GetOwnerLoyaltyProgramQuery request, ILoyaltyProgramReader store, CancellationToken ct) =>
        Response<LoyaltyOwnerProgramDto>.Success(await store.GetOwnerProgramAsync(request, ct));
    public static async Task<Response<LoyaltyCampaignDto>> Handle(GetOwnerLoyaltyCampaignQuery request, ILoyaltyProgramReader store, CancellationToken ct) =>
        Response<LoyaltyCampaignDto>.Success(await store.GetOwnerCampaignAsync(request, ct));
    public static async Task<Response<LoyaltyWalletPage>> Handle(GetLoyaltyWalletQuery request, ILoyaltyProgramReader store, CancellationToken ct) =>
        Response<LoyaltyWalletPage>.Success(await store.GetWalletAsync(request, ct));
    public static async Task<Response<LoyaltyHistoryPage>> Handle(GetLoyaltyHistoryQuery request, ILoyaltyProgramReader store, CancellationToken ct) =>
        Response<LoyaltyHistoryPage>.Success(await store.GetHistoryAsync(request, ct));
    public static async Task<Response<LoyaltyPage<LoyaltyBusinessDto>>> Handle(GetOwnerLoyaltyBusinessesQuery request, ILoyaltyProgramReader store, CancellationToken ct) =>
        Response<LoyaltyPage<LoyaltyBusinessDto>>.Success(await store.GetOwnerBusinessesAsync(request, ct));
    public static async Task<Response<LoyaltyPage<LoyaltyProgramSummary>>> Handle(GetOwnerLoyaltyProgramsQuery request, ILoyaltyProgramReader store, CancellationToken ct) =>
        Response<LoyaltyPage<LoyaltyProgramSummary>>.Success(await store.GetOwnerProgramsAsync(request, ct));
    public static async Task<Response<LoyaltyPage<LoyaltyCampaignDto>>> Handle(GetOwnerLoyaltyCampaignsQuery request, ILoyaltyProgramReader store, CancellationToken ct) =>
        Response<LoyaltyPage<LoyaltyCampaignDto>>.Success(await store.GetOwnerCampaignsAsync(request, ct));
}
