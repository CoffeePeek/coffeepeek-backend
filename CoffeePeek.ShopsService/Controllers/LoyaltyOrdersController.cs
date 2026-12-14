using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.ShopsService.Controllers.Loyalty;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace CoffeePeek.ShopsService.Controllers;

/// <summary>Decide a previously reserved order. The transaction verifies the original actor's current access.</summary>
[ApiController, Authorize, Route("api/loyalty/work/orders"), Tags("Loyalty")]
[RequestSizeLimit(4096)]
[ProducesErrorResponseType(typeof(ErrorResponse))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<Response<LoyaltyOrderOutcomeDto>>(StatusCodes.Status200OK)]
[ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
[ProducesResponseType<ErrorResponse>(StatusCodes.Status409Conflict)]
[ProducesResponseType<ErrorResponse>(StatusCodes.Status429TooManyRequests)]
[ProducesResponseType<ErrorResponse>(StatusCodes.Status503ServiceUnavailable)]
public sealed class LoyaltyOrdersController(IMessageBus bus, IUserContext user, IConfiguration configuration,
    LoyaltyOrderRateLimits limits) : ControllerBase
{
    /// <summary>Confirm payment against the exact quote; the outcome may require review.</summary>
    [HttpPost("{orderId:guid}/confirm")]
    public Task<IActionResult> Confirm(Guid orderId, ConfirmLoyaltyOrderRequest request, CancellationToken ct) =>
        Send(orderId, request.RequestId, request.QuoteRevision, request, ct);

    /// <summary>Release the original staff member's reservation without accepting a client quote ID.</summary>
    [HttpPost("{orderId:guid}/cancel")]
    public Task<IActionResult> Cancel(Guid orderId, CancelLoyaltyOrderRequest request, CancellationToken ct) =>
        Send(orderId, request.RequestId, request.QuoteRevision, null, ct);

    private async Task<IActionResult> Send(Guid order, Guid request, int revision, ConfirmLoyaltyOrderRequest? payment, CancellationToken ct)
    {
        var actor = user.GetUserIdOrThrow();
        if (!configuration.GetValue<bool>("Loyalty:OrdersEnabled") || !configuration.GetValue<bool>("Loyalty:AccessEnabled") ||
            !configuration.GetValue<bool>("Loyalty:ProgramsEnabled") || !configuration.GetValue<bool>("Loyalty:PresentationsEnabled"))
            return StatusCode(503, new ErrorResponse("Order decisions are disabled.", "FEATURE_DISABLED"));
        if (order == Guid.Empty || request == Guid.Empty || revision <= 0 ||
            payment is not null && (!payment.PaymentConfirmed || payment.QuoteId == Guid.Empty))
            return BadRequest(new ErrorResponse("Invalid order input.", "INVALID_REQUEST"));
        if (limits.RetryAfter(actor, payment is not null) is > 0 and var seconds)
        {
            Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return StatusCode(429, new ErrorResponse("Try again later.", "RATE_LIMITED"));
        }

        object command = payment is null
            ? new CancelLoyaltyOrderCommand(actor, request, order, revision)
            : new ConfirmLoyaltyOrderCommand(actor, request, order, payment.QuoteId, revision, payment.PaymentConfirmed);
        var result = await bus.InvokeAsync<Response<LoyaltyOrderOutcomeDto>>(command, ct);
        if (!result.IsSuccess) return StatusCode(result.StatusCode ?? 400, result);
        if (payment is null && result.Data?.State is "Committed" or "ReviewRequired")
            return Conflict(new ErrorResponse("Read the order outcome.", "ORDER_BUSY"));
        return Ok(result);
    }
}
