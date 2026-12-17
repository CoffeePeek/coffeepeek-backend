using CoffeePeek.Contract.Dtos.Coffee;

namespace CoffeePeek.MediaService.Services.CoffeeCutouts;

public interface ICoffeeCutoutCandidateSource
{
    Task<CoffeeCutoutCandidate[]> ReadAsync(Guid? afterPhotoId, int limit, CancellationToken ct);
}
