using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Shared.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CoffeePeek.AccountService.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/me/notifications/streak")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class StreakNotificationsController(IStreakSnapshotClient streak, IUserContext user) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(string timeZone, CancellationToken ct) =>
        Ok(await streak.ReadAsync(user.GetUserIdOrThrow(), timeZone, ct));
}
