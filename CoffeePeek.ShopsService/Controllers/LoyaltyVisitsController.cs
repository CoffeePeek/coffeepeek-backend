using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.ShopsService.Controllers.Loyalty;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace CoffeePeek.ShopsService.Controllers;

/// <summary>The café's QR and the drink a guest confirms after scanning it.</summary>
[ApiController, Authorize, Route("api/loyalty"), Tags("Loyalty")]
[RequestSizeLimit(4096)]
[ProducesErrorResponseType(typeof(ErrorResponse))]
[ProducesResponseType<ErrorResponse>(StatusCodes.Status429TooManyRequests)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class LoyaltyVisitsController(IMessageBus bus, IUserContext user, LoyaltyPresentationLimits limits) : ControllerBase
{
    /// <summary>The one-minute QR for the phone of this café's owner or barista.</summary>
    [HttpGet("work/shops/{shopId:guid}/qr")]
    [ProducesResponseType<Response<LoyaltyShopQrDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> PhoneQr(Guid shopId, CancellationToken ct) =>
        Send<LoyaltyShopQrDto>(actor => new GetLoyaltyPhoneQrQuery(actor, shopId), true, ct);

    /// <summary>The permanent QR for printing, only for the café's owner.</summary>
    [HttpGet("owner/shops/{shopId:guid}/printed-qr")]
    [ProducesResponseType<Response<LoyaltyShopQrDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> PrintedQr(Guid shopId, CancellationToken ct) =>
        Send<LoyaltyShopQrDto>(actor => new GetLoyaltyPrintedQrQuery(actor, shopId), true, ct);

    /// <summary>Read the guest's progress and suitable drinks. Nothing is counted.</summary>
    [HttpPost("visits/scan")]
    [ProducesResponseType<Response<LoyaltyVisitPreviewDto>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Scan(ScanLoyaltyQrRequest r, CancellationToken ct) =>
        Send<LoyaltyVisitPreviewDto>(actor => new ScanLoyaltyQrQuery(actor, r.ShopId, r.Code), false, ct);

    /// <summary>Confirm the drink: adds one stamp or applies the benefit that is due.</summary>
    [HttpPost("visits")]
    [ProducesResponseType<Response<LoyaltyVisitDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Confirm(ConfirmLoyaltyVisitRequest r, CancellationToken ct) =>
        Send<LoyaltyVisitDto>(actor => new ConfirmLoyaltyVisitCommand(actor, r.RequestId, r.ShopId, r.DrinkId, r.VisitToken), false, ct);

    private async Task<IActionResult> Send<T>(Func<Guid, object> create, bool issue, CancellationToken ct)
    {
        var actor = user.GetUserIdOrThrow();
        if (limits.RetryAfter(actor, issue) is > 0 and var seconds)
        {
            Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return StatusCode(429, new ErrorResponse("Try again later.", "RATE_LIMITED"));
        }
        var result = await bus.InvokeAsync<Response<T>>(create(actor), ct);
        return result.IsSuccess ? Ok(result) : StatusCode(result.StatusCode ?? 400, result);
    }
}
