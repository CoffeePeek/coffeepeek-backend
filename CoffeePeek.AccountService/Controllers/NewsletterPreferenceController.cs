using CoffeePeek.Account.Application.Features.Newsletter;
using CoffeePeek.AccountService.Controllers.Contracts;
using CoffeePeek.Shared.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CoffeePeek.AccountService.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/me/notifications/newsletter")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class NewsletterPreferenceController(INewsletterPreferenceStore store, IUserContext user) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<NewsletterPreference>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken ct) =>
        Ok(await store.GetAsync(user.GetUserIdOrThrow(), ct));

    // PUT true records an affirmative user action. A client must never issue it during initialization.
    [HttpPut]
    [ProducesResponseType<NewsletterPreference>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Set([FromBody] SetNewsletterPreferenceRequest request, CancellationToken ct) =>
        Ok(await store.SetAsync(user.GetUserIdOrThrow(), request.Enabled, request.Revision, ct));
}
