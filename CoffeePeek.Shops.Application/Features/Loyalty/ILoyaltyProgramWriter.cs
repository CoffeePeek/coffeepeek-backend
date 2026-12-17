namespace CoffeePeek.Shops.Application.Features.Loyalty;
public interface ILoyaltyProgramWriter
{
    Task<LoyaltyBusinessDto> CreateBusinessAsync(CreateLoyaltyBusinessCommand request, CancellationToken ct);
    Task<LoyaltyOwnerProgramDto> CreateProgramAsync(CreateLoyaltyProgramCommand request, CancellationToken ct);
    Task<LoyaltyOwnerProgramDto> SaveDraftAsync(SaveLoyaltyProgramDraftCommand request, CancellationToken ct);
    Task<LoyaltyOwnerProgramDto> PublishProgramAsync(PublishLoyaltyProgramCommand request, CancellationToken ct);
    Task<LoyaltyOwnerProgramDto> PauseProgramAsync(PauseLoyaltyProgramCommand request, CancellationToken ct);
    Task<LoyaltyCampaignDto> CreateCampaignAsync(CreateLoyaltyCampaignCommand request, CancellationToken ct);
    Task<LoyaltyCampaignDto> EditCampaignAsync(EditLoyaltyCampaignCommand request, CancellationToken ct);
    Task<LoyaltyCampaignDto> PublishCampaignAsync(PublishLoyaltyCampaignCommand request, CancellationToken ct);
    Task<LoyaltyCampaignDto> StopCampaignAsync(StopLoyaltyCampaignCommand request, CancellationToken ct);
    Task<LoyaltyClaimedCouponDto> ClaimAsync(ClaimLoyaltyCampaignCommand request, CancellationToken ct);
    Task<LoyaltyCardDto> JoinAsync(JoinLoyaltyProgramCommand request, CancellationToken ct);
}
