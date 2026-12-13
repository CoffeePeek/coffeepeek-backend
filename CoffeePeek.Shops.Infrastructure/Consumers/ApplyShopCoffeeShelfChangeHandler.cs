using CoffeePeek.Contract.Events.Moderation;
using CoffeePeek.Contract.Events.Shops;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Repositories;
using Wolverine;

namespace CoffeePeek.Shops.Infrastructure.Consumers;

public static class ApplyShopCoffeeShelfChangeHandler
{
    public static async Task<ShopCoffeeShelfChangeResultV1> Handle(
        ApplyShopCoffeeShelfChangeV1 command, ShopCoffeeShelfChangeProcessor processor,
        ShopsDbContext db, IMessageBus bus, CancellationToken ct)
    {
        var receipt = await processor.ApplyAsync(command, bus, ct);
        await db.SaveChangesAsync(ct);
        return new(receipt.RequestId, receipt.ShopId, receipt.ReviewerId, receipt.RejectionReason, receipt.CompletedAtUtc);
    }
}
