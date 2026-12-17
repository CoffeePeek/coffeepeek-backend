using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.ShopsService.Controllers.Loyalty;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace CoffeePeek.ShopsService.Controllers;

/// <summary>Server-issued presentations and non-mutating reads, never payment confirmation.</summary>
[ApiController, Authorize, Route("api/loyalty"), Tags("Loyalty")]
[RequestSizeLimit(4096)]
[ProducesErrorResponseType(typeof(ErrorResponse))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class LoyaltyPresentationsController(IMessageBus bus, IUserContext user,
    LoyaltyPresentationLimits limits) : ControllerBase
{
    public sealed record CheckinRequest(Guid CheckInAttemptId, Guid CoffeeShopId);
    public sealed record ScanRequest(Guid CoffeeShopId, string Token)
    {
        public override string ToString() => nameof(ScanRequest);
    }

    [HttpPost("checkins")]
    [ProducesResponseType<Response<LoyaltyCheckinDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Checkin(CheckinRequest r, CancellationToken ct) =>
        Send<LoyaltyCheckinDto>(actor => new LoyaltyCheckinCommand(actor, r.CheckInAttemptId, r.CoffeeShopId, null), ct, true);

    [HttpGet("me/checkins/{checkInAttemptId:guid}")]
    [ProducesResponseType<Response<LoyaltyCheckinDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> CheckinStatus(Guid checkInAttemptId, CancellationToken ct) =>
        Send<LoyaltyCheckinDto>(actor => new LoyaltyCheckinCommand(actor, checkInAttemptId, Guid.Empty, null, true), ct, false);

    [HttpPost("work/checkins/scan")]
    [ProducesResponseType<Response<LoyaltyCheckinDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> ScanCheckin(ScanRequest r, CancellationToken ct) =>
        Send<LoyaltyCheckinDto>(actor => new LoyaltyCheckinCommand(actor, Guid.Empty, r.CoffeeShopId, r.Token ?? ""), ct, false);

    /// <summary>Issue or safely retry one short-lived code for the authenticated member.</summary>
    [HttpPost("presentations")]
    [ProducesResponseType<Response<LoyaltyPresentationDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status429TooManyRequests)]
    public Task<IActionResult> Issue(IssueLoyaltyPresentationRequest r, CancellationToken ct) =>
        Send<LoyaltyPresentationDto>(actor => new IssueLoyaltyPresentationCommand(actor, r.RequestId, r.MembershipId, r.Purpose, r.CouponId), ct, true);

    /// <summary>Inspect the selected benefit at an authorized point without consuming it.</summary>
    [HttpPost("work/presentations/resolve")]
    [ProducesResponseType<Response<LoyaltyResolvedPresentationDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status429TooManyRequests)]
    public Task<IActionResult> Resolve(ResolveLoyaltyPresentationRequest r, CancellationToken ct) =>
        Send<LoyaltyResolvedPresentationDto>(actor => new ResolveLoyaltyPresentationQuery(actor, r.Token, r.PointId), ct, false);

    /// <summary>Read the current member's own order outcome.</summary>
    [HttpGet("me/orders/{orderId:guid}")]
    [ProducesResponseType<Response<LoyaltyOrderOutcomeDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Mine(Guid orderId, CancellationToken ct) =>
        Send<LoyaltyOrderOutcomeDto>(actor => new GetLoyaltyOrderQuery(actor, orderId, false), ct);

    /// <summary>Read an order as its still-authorized work actor or the current owner.</summary>
    [HttpGet("work/orders/{orderId:guid}")]
    [ProducesResponseType<Response<LoyaltyOrderOutcomeDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Work(Guid orderId, CancellationToken ct) =>
        Send<LoyaltyOrderOutcomeDto>(actor => new GetLoyaltyOrderQuery(actor, orderId, true), ct);

    private async Task<IActionResult> Send<T>(Func<Guid, object> create, CancellationToken ct, bool? issue = null)
    {
        var actor = user.GetUserIdOrThrow();
        if (issue.HasValue && limits.RetryAfter(actor, issue.Value) is > 0 and var seconds)
        {
            Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return StatusCode(429, new ErrorResponse("Try again later.", "RATE_LIMITED"));
        }
        var result = await bus.InvokeAsync<Response<T>>(create(actor), ct);
        return result.IsSuccess ? Ok(result) : StatusCode(result.StatusCode ?? 400, result);
    }
}
