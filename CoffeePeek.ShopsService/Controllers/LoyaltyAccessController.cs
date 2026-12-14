using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.ShopsService.Controllers.Loyalty;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;
namespace CoffeePeek.ShopsService.Controllers;

/// <summary>Authenticated, resource-scoped Loyalty staff administration. Disabled until explicitly configured.</summary>
/// <param name="bus">Application command bus.</param>
/// <param name="user">Trusted gateway identity.</param>
/// <param name="configuration">Host feature availability.</param>
[ApiController]
[Authorize]
[Route("api/loyalty")]
[Tags("Loyalty")]
[ProducesErrorResponseType(typeof(ErrorResponse))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class LoyaltyAccessController(IMessageBus bus, IUserContext user, IConfiguration configuration) : ControllerBase
{
    /// <summary>Lists current working points for the authenticated account.</summary>
    [HttpGet("work/access")]
    [ProducesResponseType<Response<LoyaltyWorkPoint[]>>(StatusCodes.Status200OK)]
    public Task<IActionResult> WorkAccess(CancellationToken ct) =>
        Send<LoyaltyWorkPoint[]>(new GetLoyaltyWorkAccessQuery(user.GetUserIdOrThrow()), ct);

    /// <summary>Lists staff and invitation metadata for the current owner, excluding tokens.</summary>
    [HttpGet("owner/businesses/{id:guid}/staff")]
    [ProducesResponseType<Response<LoyaltyStaffAccessDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Staff(Guid id, CancellationToken ct) =>
        Send<LoyaltyStaffAccessDto>(new GetLoyaltyStaffQuery(user.GetUserIdOrThrow(), id), ct);

    /// <summary>Invites an existing account to specific points.</summary>
    [HttpPost("owner/businesses/{id:guid}/invitations")]
    [ProducesResponseType<Response<LoyaltyInvitationDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Invite(Guid id, InviteLoyaltyStaffRequest request, CancellationToken ct) =>
        Send<LoyaltyInvitationDto>(new InviteLoyaltyStaffCommand(user.GetUserIdOrThrow(), id, request.RequestId,
            request.RecipientUserId, request.PointIds, request.ExpiresAtUtc), ct);

    /// <summary>Accepts a recipient-bound invitation once.</summary>
    [HttpPost("invitations/{id:guid}/accept")]
    [ProducesResponseType<Response<LoyaltyGrantDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Accept(Guid id, AcceptLoyaltyInvitationRequest request, CancellationToken ct) =>
        Send<LoyaltyGrantDto>(new AcceptLoyaltyInvitationCommand(user.GetUserIdOrThrow(), request.BusinessId,
            id, request.RequestId, request.OneTimeToken), ct);

    /// <summary>Revokes the selected grant with optimistic revision checking.</summary>
    [HttpPost("owner/grants/{id:guid}/revoke")]
    [ProducesResponseType<Response<LoyaltyGrantDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Revoke(Guid id, RevokeLoyaltyGrantRequest request, CancellationToken ct) =>
        Send<LoyaltyGrantDto>(new RevokeLoyaltyGrantCommand(user.GetUserIdOrThrow(), request.BusinessId,
            id, request.RequestId, request.ExpectedRevision), ct);

    private async Task<IActionResult> Send<T>(object command, CancellationToken ct)
    {
        if (!configuration.GetValue<bool>("Loyalty:AccessEnabled"))
            return StatusCode(503, new ErrorResponse("Loyalty is not enabled.", "FEATURE_DISABLED"));
        var response = await bus.InvokeAsync<Response<T>>(command, ct);
        return response.IsSuccess ? Ok(response) : StatusCode(response.StatusCode ?? 400, response);
    }
}
