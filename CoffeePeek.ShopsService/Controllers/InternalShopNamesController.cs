using CoffeePeek.Contract.Dtos.Internal;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CoffeePeek.ShopsService.Controllers;

/// <summary>Minimal server-to-server shop lookup for moderation notifications.</summary>
[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("internal/shops")]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class InternalShopNamesController(
    IQueryCoffeeShopRepository shops, IOptions<GatewayAuthOptions> options) : ControllerBase
{
    /// <summary>Returns only the requested shop's identity and display name after gateway authentication.</summary>
    [HttpGet("{id:guid}/name")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        if (!GatewayAuthVerifier.IsTrusted(Request.Headers[GatewayHeaderConsts.XGatewayAuth], options.Value.SecretKey))
            return Unauthorized();

        var names = await shops.GetShopNamesByIdsAsync([id], ct);
        return names.TryGetValue(id, out var name) ? Ok(new ShopNameDto(id, name)) : NotFound();
    }
}
