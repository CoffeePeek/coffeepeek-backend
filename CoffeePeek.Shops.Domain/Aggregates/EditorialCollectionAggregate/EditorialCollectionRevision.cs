using CoffeePeek.Shared.Kernel.Exceptions;
namespace CoffeePeek.Shops.Domain.Aggregates.EditorialCollectionAggregate;

/// <summary>Immutable saved document; current shop labels/status are projected separately.</summary>
public sealed class EditorialCollectionRevision
{
    public Guid Id { get; private set; }
    public Guid CollectionId { get; private set; }
    public long Number { get; private set; }
    public string TitleRu { get; private set; } = "";
    public string? TitleBe { get; private set; }
    public string? DescriptionRu { get; private set; }
    public string? DescriptionBe { get; private set; }
    public string Scope { get; private set; } = "Global";
    public Guid? CityId { get; private set; }
    public int SortOrder { get; private set; }
    public Guid? CoverPhotoId { get; private set; }
    public string? CoverStorageKey { get; private set; }
    public string? CoverContentType { get; private set; }
    public long? CoverSizeBytes { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    private readonly List<EditorialCollectionRevisionItem> _items = [];
    public IReadOnlyList<EditorialCollectionRevisionItem> Items => _items.AsReadOnly();
    private EditorialCollectionRevision() { }
    public static EditorialCollectionRevision Create(Guid collectionId, long number, Guid actor,
        string titleRu, string? titleBe, string? descriptionRu, string? descriptionBe, string scope, Guid? cityId, int sortOrder,
        Guid? coverPhotoId, string? storageKey, string? contentType, long? sizeBytes,
        IEnumerable<(Guid ShopId, string? NoteRu, string? NoteBe)> items)
    {
        var selected = items.ToArray();
        if (collectionId == Guid.Empty || actor == Guid.Empty || number < 1 || string.IsNullOrWhiteSpace(titleRu)
            || titleRu.Trim().Length > 100 || titleBe?.Length > 100 || descriptionRu?.Length > 1000 || descriptionBe?.Length > 1000
            || scope is not ("City" or "Global") || (scope == "City" ? cityId == null || cityId == Guid.Empty : cityId != null)
            || sortOrder is < 0 or > 100000 || selected.Length > 50 || selected.Any(i => i.ShopId == Guid.Empty || i.NoteRu?.Length > 300 || i.NoteBe?.Length > 300)
            || selected.Select(i => i.ShopId).Distinct().Count() != selected.Length
            || titleRu.Any(char.IsControl) || titleBe?.Any(char.IsControl) == true
            || !ValidCover(coverPhotoId, storageKey, contentType, sizeBytes))
            throw new DomainException("Invalid editorial collection details.");
        var id = Guid.NewGuid();
        var revision = new EditorialCollectionRevision { Id = id, CollectionId = collectionId, Number = number, CreatedBy = actor, CreatedAtUtc = DateTime.UtcNow,
            TitleRu = titleRu.Trim(), TitleBe = Clean(titleBe), DescriptionRu = Clean(descriptionRu), DescriptionBe = Clean(descriptionBe),
            Scope = scope, CityId = cityId, SortOrder = sortOrder, CoverPhotoId = coverPhotoId,
            CoverStorageKey = storageKey, CoverContentType = contentType, CoverSizeBytes = sizeBytes };
        revision._items.AddRange(selected.Select((i, p) => new EditorialCollectionRevisionItem(id, i.ShopId, p, Clean(i.NoteRu), Clean(i.NoteBe))));
        return revision;
    }
    private static bool ValidCover(Guid? photo, string? key, string? type, long? size) => photo == null
        ? key == null && type == null && size == null
        : photo != Guid.Empty && !string.IsNullOrWhiteSpace(key) && key.Length <= 255
            && type is "image/jpeg" or "image/png" or "image/webp" && size is > 0;
    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
