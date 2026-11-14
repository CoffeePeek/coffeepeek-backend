namespace CoffeePeek.MediaService.Services;

internal static class AvatarPhotoStorageKey
{
    public const string UploadPrefix = "avatars/uploads";
    public const string ConfirmedPrefix = "avatars/confirmed/";

    public static string Confirmed(Guid photoId, string extension) => $"{ConfirmedPrefix}{photoId:N}.{extension}";
}
