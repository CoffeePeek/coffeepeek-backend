using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace CoffeePeek.ShopsService.Controllers.Loyalty;

/// <summary>Sends a request on behalf of the signed-in user within that user's rate limit.</summary>
public abstract class LoyaltyLimitedController(IMessageBus bus, IUserContext user, LoyaltyPresentationLimits limits) : ControllerBase
{
    /// <summary><paramref name="issue"/> selects the stricter limit.</summary>
    protected async Task<IActionResult> Send<T>(Func<Guid, object> create, bool issue, CancellationToken ct)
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
