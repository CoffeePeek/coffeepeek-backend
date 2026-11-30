using CoffeePeek.Contract.Dtos.Discovery;
namespace CoffeePeek.Contract.Dtos.EditorialCollections;

public sealed class EditorialCollectionPublicItem
{
    public Guid ShopId { get; init; }
    public PublicAddress Address { get; init; } = new();
    public string Name { get; init; } = "";
    public Photo? CoverPhoto { get; init; }
    public decimal? Rating { get; init; }
    public int CheckInCount { get; init; }
    public bool? IsOpen { get; init; }
    public string? CityName { get; init; }
    public string? StreetAddress { get; init; }
    public string? Note { get; init; }
}
