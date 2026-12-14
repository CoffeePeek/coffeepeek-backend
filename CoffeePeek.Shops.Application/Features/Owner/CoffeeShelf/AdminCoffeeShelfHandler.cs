using System.Net;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Shared.Kernel.Response;
using Wolverine;

namespace CoffeePeek.Shops.Application.Features.Owner.CoffeeShelf;

public static class AdminCoffeeShelfHandler
{
    public static async Task<Response<OwnerCoffeeShelfDto>> Handle(
        GetAdminCoffeeShelfQuery query, IOwnerCoffeeShelfStore store, CancellationToken ct)
    {
        if (query.AdminUserId == Guid.Empty) return Unauthorized();
        var shelf = await store.ReadForAdminAsync(query.ShopId, ct);
        return shelf is null ? OwnerCoffeeShelfHandler.Missing() : Response<OwnerCoffeeShelfDto>.Success(shelf);
    }

    public static async Task<Response<OwnerCoffeeShelfDto>> Handle(
        ReplaceAdminCoffeeShelfCommand command, IOwnerCoffeeShelfStore store, IMessageBus bus, CancellationToken ct)
    {
        if (command.AdminUserId == Guid.Empty) return Unauthorized();
        var shop = await store.LockShopAsync(command.ShopId, ct);
        return shop is null ? OwnerCoffeeShelfHandler.Missing() :
            await OwnerCoffeeShelfHandler.ReplaceLockedAsync(shop, command.ExpectedRevision, command.Items, store, bus, ct);
    }

    private static Response<OwnerCoffeeShelfDto> Unauthorized() =>
        Response<OwnerCoffeeShelfDto>.Error(HttpStatusCode.Unauthorized, "Admin identity is required.");
}
