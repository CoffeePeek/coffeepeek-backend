using CoffeePeek.Contract.Events.Photo;
using CoffeePeek.Shops.Application.Features.CoffeeCatalog;

namespace CoffeePeek.Shops.Infrastructure.Consumers;

public static class CoffeeCutoutCompletedHandler
{
    public static Task Handle(CoffeeCutoutCompletedEvent message, ICoffeeCutoutProjection projection, CancellationToken ct) =>
        projection.ApplyAsync(message, ct);
}
