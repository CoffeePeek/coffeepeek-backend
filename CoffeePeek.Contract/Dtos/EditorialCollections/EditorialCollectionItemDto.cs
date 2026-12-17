namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed class EditorialCollectionItemDto
{
    public Guid ShopId { get; init; }
    public string? Slug { get; init; }
    public string Name { get; init; } = "";
    public string? Address { get; init; }
    public Guid? CityId { get; init; }
    public string? CityName { get; init; }
    public bool Available { get; init; }
    public string? UnavailableReason { get; init; }
    public string? CoverUrl { get; init; }
    public decimal? Rating { get; init; }
    public int CheckInCount { get; init; }
    public bool? IsOpen { get; init; }
    public string? NoteRu { get; init; }
    public string? NoteBe { get; init; }
}
