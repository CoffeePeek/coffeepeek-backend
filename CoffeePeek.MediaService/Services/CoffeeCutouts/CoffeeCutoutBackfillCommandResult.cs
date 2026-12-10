namespace CoffeePeek.MediaService.Services.CoffeeCutouts;

public sealed record CoffeeCutoutBackfillCommandResult(
    CoffeeCutoutBackfillCommandOutcome Outcome,
    string? Error = null)
{
    public static CoffeeCutoutBackfillCommandResult Succeeded() => new(CoffeeCutoutBackfillCommandOutcome.Succeeded);
    public static CoffeeCutoutBackfillCommandResult NotFound() => new(CoffeeCutoutBackfillCommandOutcome.NotFound);
    public static CoffeeCutoutBackfillCommandResult InvalidArgument(string error) => new(CoffeeCutoutBackfillCommandOutcome.InvalidArgument, error);
    public static CoffeeCutoutBackfillCommandResult RecipeConflict(string error) => new(CoffeeCutoutBackfillCommandOutcome.RecipeConflict, error);
}
