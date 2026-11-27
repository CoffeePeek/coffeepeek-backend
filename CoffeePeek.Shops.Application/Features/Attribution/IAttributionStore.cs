using CoffeePeek.Contract.Dtos.Attribution;
namespace CoffeePeek.Shops.Application.Features.Attribution;
/// <summary>Attribution module write boundary. Controllers never access EF directly.</summary>
public interface IAttributionStore
{
    Task<AttributionResult<AttributionPublisherDto>> CreatePublisherAsync(AttributionCreatePublisherRequest request, AttributionCall call, CancellationToken ct);
    Task<AttributionResult<AttributionCampaignDto>> CreateCampaignAsync(AttributionCreateCampaignRequest request, AttributionCall call, CancellationToken ct);
    Task<AttributionPublisherDto> PatchPublisherAsync(Guid id, AttributionPatchPublisherRequest request, long revision, Guid actor, CancellationToken ct);
    Task<AttributionCampaignDto> PatchCampaignAsync(Guid id, AttributionPatchCampaignRequest request, long revision, Guid actor, CancellationToken ct);
    Task<AttributionPage<AttributionPublisherDto>> ListPublishersAsync(AttributionListQuery query, CancellationToken ct);
    Task<AttributionPage<AttributionCampaignDto>> CampaignsAsync(AttributionListQuery query, CancellationToken ct);
    Task<AttributionResult<AttributionLinkDto>> CreateLinkAsync(AttributionCreateLinkRequest request, AttributionCall call, CancellationToken ct);
    Task<AttributionResult<AttributionLinkDto>> CreateShareAsync(AttributionShareRequest request, AttributionCall call, CancellationToken ct);
    Task<AttributionPage<AttributionLinkDto>> LinksAsync(AttributionListQuery query, CancellationToken ct);
    Task<AttributionLinkDto> LinkAsync(Guid id, CancellationToken ct);
    Task<AttributionLinkDto> PatchLinkAsync(Guid id, AttributionPatchLinkRequest request, long revision, Guid actor, CancellationToken ct);
    Task<AttributionResolveDto> ResolveAsync(string code, CancellationToken ct);
    Task<AttributionResult<AttributionTouchDto>> TouchAsync(AttributionTouchRequest request, AttributionCall call, CancellationToken ct);
    Task<AttributionResult<AttributionClaimDto>> ClaimAsync(AttributionClaimRequest request, AttributionCall call, CancellationToken ct);
    Task<AttributionResult<AttributionInstallationDto>> InstallationAsync(AttributionInstallationRequest request, AttributionCall call, CancellationToken ct);
    Task<AttributionResult<AttributionDownloadDto>> DownloadAsync(AttributionDownloadRequest request, AttributionCall call, CancellationToken ct);
    Task<string> ApplyDownloadHandoffAsync(string channel, string token, string destination, CancellationToken ct);
    Task RevokeObserverAsync(string token, CancellationToken ct);
}
