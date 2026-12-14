using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.ShopsService.Controllers.Loyalty;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;
namespace CoffeePeek.ShopsService.Controllers;

/// <summary>Authenticated program management and personal wallet.</summary>
[RequestSizeLimit(64 * 1024)]
[ApiController]
[Authorize]
[Route("api/loyalty")]
[Tags("Loyalty")]
[ProducesErrorResponseType(typeof(ErrorResponse))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class LoyaltyProgramsController(IMessageBus bus, IUserContext user, IConfiguration configuration) : ControllerBase
{
    [HttpPost("owner/businesses")]
    [ProducesResponseType<Response<LoyaltyBusinessDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> CreateBusiness(CreateLoyaltyBusinessRequest r, CancellationToken ct) =>
        Send<LoyaltyBusinessDto>(new CreateLoyaltyBusinessCommand(user.GetUserIdOrThrow(), r.RequestId, r.Title, r.ShopIds), ct);
    [HttpPost("owner/businesses/{id:guid}/programs/drafts")]
    [ProducesResponseType<Response<LoyaltyOwnerProgramDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> CreateDraft(Guid id, CreateLoyaltyRuleDraftRequest r, CancellationToken ct) =>
        Send<LoyaltyOwnerProgramDto>(new CreateLoyaltyProgramCommand(user.GetUserIdOrThrow(), id, r.RequestId, r.Rules), ct);
    [HttpPut("owner/programs/{id:guid}/draft")]
    [ProducesResponseType<Response<LoyaltyOwnerProgramDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> SaveDraft(Guid id, LoyaltyRuleDraftRequest r, CancellationToken ct) =>
        Send<LoyaltyOwnerProgramDto>(new SaveLoyaltyProgramDraftCommand(user.GetUserIdOrThrow(), r.BusinessId, id, r.RequestId, r.ExpectedRevision, r.Rules), ct);
    [HttpGet("owner/programs/{id:guid}")]
    [ProducesResponseType<Response<LoyaltyOwnerProgramDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> ReadProgram(Guid id, [FromQuery] Guid businessId, CancellationToken ct) =>
        Send<LoyaltyOwnerProgramDto>(new GetOwnerLoyaltyProgramQuery(user.GetUserIdOrThrow(), businessId, id), ct);
    [HttpPost("owner/programs/{id:guid}/publish")]
    [ProducesResponseType<Response<LoyaltyOwnerProgramDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Publish(Guid id, LoyaltyRevisionRequest r, CancellationToken ct) =>
        Send<LoyaltyOwnerProgramDto>(new PublishLoyaltyProgramCommand(user.GetUserIdOrThrow(), r.BusinessId, id, r.RequestId, r.ExpectedRevision), ct);
    [HttpPost("owner/programs/{id:guid}/pause")]
    [ProducesResponseType<Response<LoyaltyOwnerProgramDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Pause(Guid id, LoyaltyRevisionRequest r, CancellationToken ct) =>
        Send<LoyaltyOwnerProgramDto>(new PauseLoyaltyProgramCommand(user.GetUserIdOrThrow(), r.BusinessId, id, r.RequestId, r.ExpectedRevision, true), ct);
    [HttpPost("owner/programs/{id:guid}/resume")]
    [ProducesResponseType<Response<LoyaltyOwnerProgramDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Resume(Guid id, LoyaltyRevisionRequest r, CancellationToken ct) =>
        Send<LoyaltyOwnerProgramDto>(new PauseLoyaltyProgramCommand(user.GetUserIdOrThrow(), r.BusinessId, id, r.RequestId, r.ExpectedRevision, false), ct);
    [HttpPost("owner/programs/{id:guid}/campaigns")]
    [ProducesResponseType<Response<LoyaltyCampaignDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> CreateCampaign(Guid id, LoyaltyCampaignDraftRequest r, CancellationToken ct) =>
        Send<LoyaltyCampaignDto>(new CreateLoyaltyCampaignCommand(user.GetUserIdOrThrow(), r.BusinessId, id, r.RequestId, r.Terms), ct);
    [HttpPut("owner/campaigns/{id:guid}/draft")]
    [ProducesResponseType<Response<LoyaltyCampaignDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> EditCampaign(Guid id, LoyaltyCampaignDraftRequest r, CancellationToken ct) =>
        Send<LoyaltyCampaignDto>(new EditLoyaltyCampaignCommand(user.GetUserIdOrThrow(), r.BusinessId, id, r.RequestId, r.ExpectedRevision, r.Terms), ct);
    [HttpGet("owner/campaigns/{id:guid}")]
    [ProducesResponseType<Response<LoyaltyCampaignDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> ReadCampaign(Guid id, [FromQuery] Guid businessId, CancellationToken ct) =>
        Send<LoyaltyCampaignDto>(new GetOwnerLoyaltyCampaignQuery(user.GetUserIdOrThrow(), businessId, id), ct);
    [HttpPost("owner/campaigns/{id:guid}/publish")]
    [ProducesResponseType<Response<LoyaltyCampaignDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> PublishCampaign(Guid id, LoyaltyRevisionRequest r, CancellationToken ct) =>
        Send<LoyaltyCampaignDto>(new PublishLoyaltyCampaignCommand(user.GetUserIdOrThrow(), r.BusinessId, id, r.RequestId, r.ExpectedRevision), ct);
    [HttpPost("owner/campaigns/{id:guid}/stop-issuance")]
    [ProducesResponseType<Response<LoyaltyCampaignDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> StopCampaign(Guid id, LoyaltyRevisionRequest r, CancellationToken ct) =>
        Send<LoyaltyCampaignDto>(new StopLoyaltyCampaignCommand(user.GetUserIdOrThrow(), r.BusinessId, id, r.RequestId, r.ExpectedRevision), ct);
    /// <summary>Claim a published offer once for the signed-in member. Does not redeem it.</summary>
    [HttpPost("campaigns/{id:guid}/claims")]
    [RequestSizeLimit(4096)]
    [ProducesResponseType<Response<LoyaltyClaimedCouponDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Claim(Guid id, ClaimLoyaltyCampaignRequest r, CancellationToken ct)
    {
        if (!configuration.GetValue<bool>("Loyalty:ClaimsEnabled") ||
            !configuration.GetValue<bool>("Loyalty:AccessEnabled") || !configuration.GetValue<bool>("Loyalty:PresentationsEnabled"))
            return Task.FromResult<IActionResult>(StatusCode(503, new ErrorResponse("Claims are not enabled.", "FEATURE_DISABLED")));
        return Send<LoyaltyClaimedCouponDto>(new ClaimLoyaltyCampaignCommand(user.GetUserIdOrThrow(), id, r.RequestId), ct);
    }

    [HttpPost("programs/{id:guid}/memberships")]
    [ProducesResponseType<Response<LoyaltyCardDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Join(Guid id, JoinLoyaltyProgramRequest r, CancellationToken ct) =>
        Send<LoyaltyCardDto>(new JoinLoyaltyProgramCommand(user.GetUserIdOrThrow(), id, r.RequestId), ct);
    [HttpGet("me/wallet")]
    [ProducesResponseType<Response<LoyaltyWalletPage>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Wallet(CancellationToken ct, [FromQuery] string? cursor = null, [FromQuery] int limit = 20) =>
        Send<LoyaltyWalletPage>(new GetLoyaltyWalletQuery(user.GetUserIdOrThrow(), cursor, limit), ct);
    [HttpGet("me/memberships/{id:guid}/history")]
    [ProducesResponseType<Response<LoyaltyHistoryPage>>(StatusCodes.Status200OK)]
    public Task<IActionResult> History(Guid id, CancellationToken ct, [FromQuery] string? cursor = null, [FromQuery] int limit = 20) =>
        Send<LoyaltyHistoryPage>(new GetLoyaltyHistoryQuery(user.GetUserIdOrThrow(), id, cursor, limit), ct);
    [HttpGet("owner/businesses")]
    [ProducesResponseType<Response<LoyaltyPage<LoyaltyBusinessDto>>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Businesses(CancellationToken ct, [FromQuery] string? cursor = null, [FromQuery] int limit = 20) =>
        Send<LoyaltyPage<LoyaltyBusinessDto>>(new GetOwnerLoyaltyBusinessesQuery(user.GetUserIdOrThrow(), cursor, limit), ct);
    [HttpGet("owner/businesses/{id:guid}/programs")]
    [ProducesResponseType<Response<LoyaltyPage<LoyaltyProgramSummary>>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Programs(Guid id, CancellationToken ct, [FromQuery] string? cursor = null, [FromQuery] int limit = 20) =>
        Send<LoyaltyPage<LoyaltyProgramSummary>>(new GetOwnerLoyaltyProgramsQuery(user.GetUserIdOrThrow(), id, cursor, limit), ct);
    [HttpGet("owner/programs/{id:guid}/campaigns")]
    [ProducesResponseType<Response<LoyaltyPage<LoyaltyCampaignDto>>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Campaigns(Guid id, [FromQuery] Guid businessId, CancellationToken ct, [FromQuery] string? cursor = null, [FromQuery] int limit = 20) =>
        Send<LoyaltyPage<LoyaltyCampaignDto>>(new GetOwnerLoyaltyCampaignsQuery(user.GetUserIdOrThrow(), businessId, id, cursor, limit), ct);
    private async Task<IActionResult> Send<T>(object command, CancellationToken ct)
    {
        if (!configuration.GetValue<bool>("Loyalty:ProgramsEnabled")) return StatusCode(503, new ErrorResponse("Loyalty programs are not enabled.", "FEATURE_DISABLED"));
        var response = await bus.InvokeAsync<Response<T>>(command, ct);
        return response.IsSuccess ? Ok(response) : StatusCode(response.StatusCode ?? 400, response);
    }
}
