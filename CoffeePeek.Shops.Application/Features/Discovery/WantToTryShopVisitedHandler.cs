namespace CoffeePeek.Shops.Application.Features.Discovery;

public static class WantToTryShopVisitedHandler
{
    public static Task Handle(WantToTryShopVisited message, IWantToTryStore wantToTry, CancellationToken ct) =>
        wantToTry.RemoveVisitedAsync(message.UserId, message.ShopId, message.CheckedInAtUtc, ct);
}
