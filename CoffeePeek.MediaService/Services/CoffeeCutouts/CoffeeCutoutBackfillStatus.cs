using CoffeePeek.MediaService.Data;

namespace CoffeePeek.MediaService.Services.CoffeeCutouts;

public sealed record CoffeeCutoutBackfillStatus(CoffeeCutoutBackfillRun Run, int Products, int UniquePhotos,
    Dictionary<string, int> Jobs, Dictionary<string, int> FailureReasons, bool Complete);
