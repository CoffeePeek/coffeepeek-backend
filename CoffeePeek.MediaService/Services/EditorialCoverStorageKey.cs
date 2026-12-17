namespace CoffeePeek.MediaService.Services;

internal static class EditorialCoverStorageKey
{
    public const string Prefix = "editorial-covers/";
    public static string Source(Guid photoId) => $"{Prefix}sealed/{photoId:N}/source";
    public static string Card(Guid photoId) => $"{Prefix}sealed/{photoId:N}/card.jpg";
    public static string Thumbnail(Guid photoId) => $"{Prefix}sealed/{photoId:N}/thumbnail.jpg";
    public static string? Variant(Guid photoId, string variant) => variant switch
    {
        "source" => Source(photoId), "card" => Card(photoId), "thumbnail" => Thumbnail(photoId), _ => null
    };
}
