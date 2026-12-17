using CoffeePeek.Contract.Dtos.Coffee;

namespace CoffeePeek.Shops.Application.Features.CoffeeCatalog;

public interface ICoffeeCutoutCandidates
{
    Task<CoffeeCutoutCandidate[]> ReadAsync(Guid? afterPhotoId, int limit, CancellationToken ct);
}
