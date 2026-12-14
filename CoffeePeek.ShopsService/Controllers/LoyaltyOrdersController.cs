using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.ShopsService.Controllers.Loyalty;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace CoffeePeek.ShopsService.Controllers;

/// <summary>Reserve and decide an order within the authenticated staff member's work scope.</summary>
[ApiController, Authorize, Route("api/loyalty/work/orders"), Tags("Loyalty")]
[ProducesErrorResponseType(typeof(ErrorResponse))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
[ProducesResponseType<ErrorResponse>(StatusCodes.Status409Conflict)]
[ProducesResponseType<ErrorResponse>(StatusCodes.Status429TooManyRequests)]
[ProducesResponseType<ErrorResponse>(StatusCodes.Status503ServiceUnavailable)]
public sealed class LoyaltyOrdersController(IMessageBus bus, IUserContext user, IConfiguration configuration,
    LoyaltyOrderRateLimits limits) : ControllerBase
{
    /// <summary>Calculate and hold an unpaid basket without charging, issuing a coupon or crediting stamps.</summary>
    [HttpPost("quotes"), RequestSizeLimit(12288)]
    [ProducesResponseType<Response<LoyaltyWorkQuoteDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Quote(LoyaltyQuoteRequest request, CancellationToken ct)
    {
        var actor = user.GetUserIdOrThrow();
        if (!Enabled()) return Disabled();
        if (request.ToInput(actor) is not { } input) return Invalid();
        if (CheckLimit(actor, LoyaltyOrderAction.Quote) is { } limited) return limited;
        var result = await bus.InvokeAsync<Response<LoyaltyWorkQuoteDto>>(input, ct);
        return result.IsSuccess ? Ok(result) : StatusCode(result.StatusCode ?? 400, result);
    }

    /// <summary>Confirm payment against the exact quote; the outcome may require review.</summary>
    [HttpPost("{orderId:guid}/confirm"), RequestSizeLimit(4096)]
    [ProducesResponseType<Response<LoyaltyOrderOutcomeDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Confirm(Guid orderId, ConfirmLoyaltyOrderRequest request, CancellationToken ct) =>
        Send(orderId, request.RequestId, request.QuoteRevision, request, ct);

    /// <summary>Release the original staff member's reservation without accepting a client quote ID.</summary>
    [HttpPost("{orderId:guid}/cancel"), RequestSizeLimit(4096)]
    [ProducesResponseType<Response<LoyaltyOrderOutcomeDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Cancel(Guid orderId, CancelLoyaltyOrderRequest request, CancellationToken ct) =>
        Send(orderId, request.RequestId, request.QuoteRevision, null, ct);

    private async Task<IActionResult> Send(Guid order, Guid request, int revision, ConfirmLoyaltyOrderRequest? payment, CancellationToken ct)
    {
        var actor = user.GetUserIdOrThrow();
        if (!Enabled()) return Disabled();
        if (order == Guid.Empty || request == Guid.Empty || revision <= 0 ||
            payment is not null && (!payment.PaymentConfirmed || payment.QuoteId == Guid.Empty))
            return Invalid();
        if (CheckLimit(actor, payment is null ? LoyaltyOrderAction.Cancel : LoyaltyOrderAction.Confirm) is { } limited)
            return limited;

        object command = payment is null
            ? new CancelLoyaltyOrderCommand(actor, request, order, revision)
            : new ConfirmLoyaltyOrderCommand(actor, request, order, payment.QuoteId, revision, payment.PaymentConfirmed);
        var result = await bus.InvokeAsync<Response<LoyaltyOrderOutcomeDto>>(command, ct);
        if (!result.IsSuccess) return StatusCode(result.StatusCode ?? 400, result);
        if (payment is null && result.Data?.State is "Committed" or "ReviewRequired")
            return Conflict(new ErrorResponse("Read the order outcome.", "ORDER_BUSY"));
        return Ok(result);
    }

    private bool Enabled() =>
        configuration.GetValue<bool>("Loyalty:OrdersEnabled") && configuration.GetValue<bool>("Loyalty:AccessEnabled") &&
        configuration.GetValue<bool>("Loyalty:ProgramsEnabled") && configuration.GetValue<bool>("Loyalty:PresentationsEnabled");

    private IActionResult Disabled() => StatusCode(503, new ErrorResponse("Loyalty orders are disabled.", "FEATURE_DISABLED"));
    private IActionResult Invalid() => BadRequest(new ErrorResponse("Invalid order input.", "INVALID_REQUEST"));

    private IActionResult? CheckLimit(Guid actor, LoyaltyOrderAction action)
    {
        var seconds = limits.RetryAfter(actor, action);
        if (seconds <= 0) return null;
        Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return StatusCode(429, new ErrorResponse("Try again later.", "RATE_LIMITED"));
    }
}
