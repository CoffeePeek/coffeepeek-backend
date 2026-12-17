namespace CoffeePeek.Contract.Dtos.Coffee;

public sealed record CoffeeCutoutCandidate(Guid MediaPhotoId, string SourceKey, Guid[] ProductIds);
