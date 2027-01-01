using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Contract.Dtos.Profiles;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using Microsoft.AspNetCore.Mvc;

namespace CoffeePeek.AccountService.Controllers;

/// <summary>Public ranking by check-ins, accepted edits and added coffee shops and roasters.</summary>
[ApiController]
[Route("api/v1/activity-leaderboard")]
[Tags("User")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesErrorResponseType(typeof(ErrorResponse))]
public sealed class ActivityLeaderboardController(IActivityLeaderboardReader leaderboard, IUserContext userContext) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<ActivityLeaderboardDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Get(CancellationToken ct, [FromQuery] string period = "month", [FromQuery] string? city = null) =>
        Ok(await leaderboard.ReadAsync(period, city, userContext.GetUserId(), ct));
}
