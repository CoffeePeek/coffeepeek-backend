using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shops.Persistance.Repositories;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CoffeePeek.ShopsService.Controllers;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InternalShopCoffeeShelfController(
    ShopCoffeeShelfChangeProcessor processor, IOptions<GatewayAuthOptions> options) : ControllerBase
{
    [HttpPost("internal/shop-coffee-shelves/{id:guid}/validate")]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Validate(Guid id, [FromQuery] string slug, [FromBody] ShopCoffeeShelfChange change, CancellationToken ct)
    {
        if (!GatewayAuthVerifier.IsTrusted(Request.Headers[GatewayHeaderConsts.XGatewayAuth], options.Value.SecretKey))
            return Unauthorized();
        return StatusCode(await processor.ValidateAsync(id, slug, change, ct));
    }
}
