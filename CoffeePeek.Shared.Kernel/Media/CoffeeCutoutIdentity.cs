namespace CoffeePeek.Shared.Kernel.Media;

public static class CoffeeCutoutIdentity
{
    public const int RecipeVersion = 1;
    public const int MaxSide = 600;
    public static bool IsDigest(string? hash) => hash is { Length: 64 } && hash.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    public static string? SourceDigest(string? key)
    {
        if (key is null || !key.StartsWith("coffees/", StringComparison.Ordinal)) return null;
        var dot = key.LastIndexOf('.');
        if (dot != 72 || key[(dot + 1)..] is not ("jpg" or "png" or "webp" or "gif" or "avif")) return null;
        var hash = key[8..dot];
        return IsDigest(hash) ? hash : null;
    }
    public static string ObjectKey(string sourceHash, int recipe, string artifactHash) =>
        $"coffees/cutouts/v{recipe}/{sourceHash}/{artifactHash}.webp";
}
