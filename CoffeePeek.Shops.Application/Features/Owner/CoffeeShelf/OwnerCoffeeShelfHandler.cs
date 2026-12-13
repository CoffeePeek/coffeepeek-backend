using System.Net;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Shared.Domain.PublicAddresses;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.CoffeeShop.ShopProfile;
using Wolverine;
using DomainShop = CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate.CoffeeShop;

namespace CoffeePeek.Shops.Application.Features.Owner.CoffeeShelf;

public static class OwnerCoffeeShelfHandler
{
    public static async Task<Response<OwnerCoffeeShelfDto>> Handle(
        GetOwnerCoffeeShelfQuery query, IOwnerCoffeeShelfStore store, CancellationToken ct)
    {
        var shelf = await store.ReadAsync(query.ShopId, query.OwnerUserId, ct);
        return shelf is null ? Missing() : Response<OwnerCoffeeShelfDto>.Success(shelf);
    }

    public static async Task<Response<OwnerCoffeeShelfDto>> Handle(
        ReplaceOwnerCoffeeShelfCommand command, IOwnerCoffeeShelfStore store, IMessageBus bus, CancellationToken ct)
    {
        var shop = await store.LockOwnedShopAsync(command.ShopId, command.OwnerUserId, ct);
        if (shop is null) return Missing();
        return await ReplaceLockedAsync(shop, command.ExpectedRevision, command.Items, store, bus, ct);
    }

    internal static async Task<Response<OwnerCoffeeShelfDto>> ReplaceLockedAsync(DomainShop shop, long expectedRevision,
        ShopCoffeeShelfSelection[] items, IOwnerCoffeeShelfStore store, IMessageBus bus, CancellationToken ct)
    {
        if (shop.ProfileRevision != expectedRevision)
            return Response<OwnerCoffeeShelfDto>.Error(HttpStatusCode.Conflict, "Shop profile changed; reload and retry.");

        if (items is null || items.Length > 100 ||
            items.Any(x => x is null || !PublicSlug.IsValid(x.CoffeeSlug) || x.WeightGrams is <= 0 or > 100000) ||
            items.DistinctBy(x => (x.CoffeeSlug, x.WeightGrams)).Count() != items.Length)
            return Invalid();

        var packs = (await store.PublishedPacksAsync(items, ct)).ToDictionary(x => (x.Slug, x.WeightGrams));
        var next = new Dictionary<(Guid, int), bool>();
        var result = new List<OwnerCoffeeShelfItemDto>();
        foreach (var item in items.OrderBy(x => x.CoffeeSlug, StringComparer.Ordinal).ThenBy(x => x.WeightGrams))
        {
            if (!packs.TryGetValue((item.CoffeeSlug, item.WeightGrams), out var pack)) return Invalid();
            next.Add((pack.Id, item.WeightGrams), item.IsAvailable);
            result.Add(new(pack.Slug, pack.Name, item.WeightGrams, item.IsAvailable));
        }

        if (await store.ReplaceAsync(shop.Id, next, ct))
        {
            shop.AdvanceProfileRevision();
            await bus.PublishAsync(new ShopProfileCacheInvalidationRequested(shop.Id));
        }
        return Response<OwnerCoffeeShelfDto>.Success(new(shop.ProfileRevision, [.. result]));
    }

    internal static Response<OwnerCoffeeShelfDto> Missing() =>
        Response<OwnerCoffeeShelfDto>.Error(HttpStatusCode.NotFound, "Shop not found.");

    private static Response<OwnerCoffeeShelfDto> Invalid() =>
        Response<OwnerCoffeeShelfDto>.Error(HttpStatusCode.BadRequest,
            "Expected up to 100 unique published coffees and existing pack weights.");
}
