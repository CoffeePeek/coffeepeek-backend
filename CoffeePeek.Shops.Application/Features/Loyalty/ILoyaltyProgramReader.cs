namespace CoffeePeek.Shops.Application.Features.Loyalty;
public interface ILoyaltyProgramReader
{
    Task<LoyaltyPublicProgramDto> GetPublicAsync(GetPublicLoyaltyProgramQuery request, CancellationToken ct);
    Task<LoyaltyOwnerProgramDto> GetOwnerProgramAsync(GetOwnerLoyaltyProgramQuery request, CancellationToken ct);
    Task<LoyaltyCampaignDto> GetOwnerCampaignAsync(GetOwnerLoyaltyCampaignQuery request, CancellationToken ct);
    Task<LoyaltyWalletPage> GetWalletAsync(GetLoyaltyWalletQuery request, CancellationToken ct);
    Task<LoyaltyHistoryPage> GetHistoryAsync(GetLoyaltyHistoryQuery request, CancellationToken ct);
    Task<LoyaltyPage<LoyaltyBusinessDto>> GetOwnerBusinessesAsync(GetOwnerLoyaltyBusinessesQuery request, CancellationToken ct);
    Task<LoyaltyPage<LoyaltyProgramSummary>> GetOwnerProgramsAsync(GetOwnerLoyaltyProgramsQuery request, CancellationToken ct);
    Task<LoyaltyPage<LoyaltyCampaignDto>> GetOwnerCampaignsAsync(GetOwnerLoyaltyCampaignsQuery request, CancellationToken ct);
}
