namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed class EditorialCollectionShopOption
{
    public Guid ShopId { get; init; }
    public string Slug { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Address { get; init; }
    public Guid? CityId { get; init; }
    public string? CityName { get; init; }
    public string? CoverUrl { get; init; }
}
