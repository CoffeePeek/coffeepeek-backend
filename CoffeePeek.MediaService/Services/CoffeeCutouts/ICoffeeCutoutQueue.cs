using CoffeePeek.MediaService.Data;

namespace CoffeePeek.MediaService.Services.CoffeeCutouts;

public interface ICoffeeCutoutQueue
{
    Task<CoffeeCutoutJob?> EnqueueAsync(Guid photoId, string sourceKey, int priority, CancellationToken ct);
}
