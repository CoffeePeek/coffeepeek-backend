using Wolverine;
using CoffeePeek.Contract.Dtos.Attribution;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Attribution;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
namespace CoffeePeek.ShopsService.Controllers;
/// <summary>Public functional links and authenticated personal sharing.</summary>
[Tags("Attribution")]
public sealed class AttributionLinksController(IAttributionStore store, IMessageBus bus, IUserContext user, IOptions<AttributionOptions> options) : AttributionControllerBase(user)
{
    [HttpGet("/l/{code}")]
    [ProducesResponseType(302)]
    public async Task<IActionResult> Open(string code, CancellationToken ct)
    {
        var resolved = await store.ResolveAsync(code, ct);
        Response.Headers["Referrer-Policy"] = "no-referrer";
        return Redirect(options.Value.PublicBaseUrl.TrimEnd('/') + resolved.CanonicalPath + "?cp_link=" + Uri.EscapeDataString(code));
    }
    [Authorize]
    [HttpPost("/api/v1/share-links")]
    [ProducesResponseType<Response<AttributionLinkDto>>(201)]
    public async Task<IActionResult> Share(AttributionShareRequest request, CancellationToken ct)
    {
        var result = await bus.InvokeAsync<AttributionResult<AttributionLinkDto>>(new CreateShareAttributionCommand(request, Call()), ct);
        return Result(result, result.Data.PublicUrl);
    }
}
