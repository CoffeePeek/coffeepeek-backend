using CoffeePeek.Account.Application.Features.Analytics;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
namespace CoffeePeek.AccountService.Controllers;
/// <summary>Trusted service-to-service attribution metadata, never routed by Gateway.</summary>
[ApiController]
[Route("internal/attribution/accounts")]
[ApiExplorerSettings(IgnoreApi = true)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InternalAttributionAccountsController(IAttributionAccountReader reader, IOptions<GatewayAuthOptions> options) : ControllerBase
{
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        if (!GatewayAuthVerifier.IsTrusted(Request.Headers[GatewayHeaderConsts.XGatewayAuth], options.Value.SecretKey))
            return Unauthorized();
        var account = await reader.GetAsync(id, ct);
        return account is null ? NotFound() : Ok(account);
    }
}
