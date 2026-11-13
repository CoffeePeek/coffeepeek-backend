using CoffeePeek.Account.Application.Features.Analytics;
using CoffeePeek.AccountService.Controllers.Contracts;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CoffeePeek.AccountService.Controllers;

[ApiController]
[Authorize]
[Route("api/Users/me/analytics-preference")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AnalyticsPreferenceController(IAnalyticsPreferenceStore store, IUserContext userContext) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct) =>
        Ok(Response<AnalyticsPreference>.Success(await store.GetAsync(userContext.GetUserIdOrThrow(), ct)));

    [HttpPut]
    public async Task<IActionResult> Set([FromBody] SetAnalyticsPreferenceRequest request, CancellationToken ct)
    {
        var accountId = userContext.GetUserIdOrThrow();
        // A mobile request created before an account switch cannot write to the replacement account.
        if (request.AccountId != accountId) return Conflict();
        return Ok(Response<AnalyticsPreference>.Success(
            await store.SetAsync(accountId, request.Enabled, request.OnlyIfUnset, ct)));
    }
}
