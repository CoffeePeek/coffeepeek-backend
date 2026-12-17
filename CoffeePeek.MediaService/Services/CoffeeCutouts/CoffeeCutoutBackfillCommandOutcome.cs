namespace CoffeePeek.MediaService.Services.CoffeeCutouts;

public enum CoffeeCutoutBackfillCommandOutcome
{
    Succeeded,
    NotFound,
    InvalidArgument,
    RecipeConflict
}
