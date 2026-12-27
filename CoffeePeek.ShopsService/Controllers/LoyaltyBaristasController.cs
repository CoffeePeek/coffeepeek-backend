using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.ShopsService.Controllers.Loyalty;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace CoffeePeek.ShopsService.Controllers;

/// <summary>Who besides the owner may show the café's QR on a phone.</summary>
[ApiController, Authorize, Route("api/loyalty"), Tags("Loyalty")]
[RequestSizeLimit(4096)]
[ProducesErrorResponseType(typeof(ErrorResponse))]
[ProducesResponseType<ErrorResponse>(StatusCodes.Status429TooManyRequests)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class LoyaltyBaristasController(IMessageBus bus, IUserContext user, LoyaltyPresentationLimits limits)
    : LoyaltyLimitedController(bus, user, limits)
{
    /// <summary>The café's baristas and unanswered invitations, only for its owner.</summary>
    [HttpGet("owner/shops/{shopId:guid}/baristas")]
    [ProducesResponseType<Response<LoyaltyBaristaDto[]>>(StatusCodes.Status200OK)]
    public Task<IActionResult> List(Guid shopId, CancellationToken ct) =>
        Send<LoyaltyBaristaDto[]>(actor => new GetLoyaltyBaristasQuery(actor, shopId), false, ct);

    /// <summary>Invite a barista by username. Repeating the call returns the current invitation or access.</summary>
    [HttpPost("owner/shops/{shopId:guid}/baristas")]
    [ProducesResponseType<Response<LoyaltyBaristaDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Add(Guid shopId, AddLoyaltyBaristaRequest r, CancellationToken ct) =>
        Send<LoyaltyBaristaDto>(actor => new AddLoyaltyBaristaCommand(actor, shopId, r.UserName), true, ct);

    /// <summary>Withdraw the invitation or the access. The barista's QR stops working at once.</summary>
    [HttpPost("owner/shops/{shopId:guid}/baristas/{baristaId:guid}/remove")]
    [ProducesResponseType<Response<LoyaltyBaristaDto[]>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Remove(Guid shopId, Guid baristaId, CancellationToken ct) =>
        Send<LoyaltyBaristaDto[]>(actor => new RemoveLoyaltyBaristaCommand(actor, shopId, baristaId), false, ct);

    /// <summary>Invitations waiting for the signed-in user.</summary>
    [HttpGet("work/invitations")]
    [ProducesResponseType<Response<LoyaltyWorkInvitationDto[]>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Invitations(CancellationToken ct) =>
        Send<LoyaltyWorkInvitationDto[]>(actor => new GetLoyaltyWorkInvitationsQuery(actor), false, ct);

    /// <summary>Accept an invitation. Returns the ones still waiting.</summary>
    [HttpPost("work/invitations/{invitationId:guid}/accept")]
    [ProducesResponseType<Response<LoyaltyWorkInvitationDto[]>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Accept(Guid invitationId, CancellationToken ct) =>
        Send<LoyaltyWorkInvitationDto[]>(actor => new AnswerLoyaltyWorkInvitationCommand(actor, invitationId, true), false, ct);

    /// <summary>Decline an invitation. Returns the ones still waiting.</summary>
    [HttpPost("work/invitations/{invitationId:guid}/decline")]
    [ProducesResponseType<Response<LoyaltyWorkInvitationDto[]>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Decline(Guid invitationId, CancellationToken ct) =>
        Send<LoyaltyWorkInvitationDto[]>(actor => new AnswerLoyaltyWorkInvitationCommand(actor, invitationId, false), false, ct);
}
