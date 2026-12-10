using CoffeePeek.Contract.Events.Photo;

namespace CoffeePeek.Shops.Application.Features.CoffeeCatalog;

public interface ICoffeeCutoutProjection
{
    Task ApplyAsync(CoffeeCutoutCompletedEvent message, CancellationToken ct);
}
