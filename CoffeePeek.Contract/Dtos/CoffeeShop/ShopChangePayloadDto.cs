using System.Text.Json.Serialization;

namespace CoffeePeek.Contract.Dtos.CoffeeShop;

public record ShopChangePayloadDto(
    string? Description = null,
    ShopChangeContactsDto? Contacts = null,
    ShopChangeGalleryDto? Photos = null,
    IReadOnlyList<Guid>? TagIds = null,
    IReadOnlyList<Guid>? RoasterIds = null,
    IReadOnlyList<Guid>? EquipmentIds = null,
    ShopChangeMenuDto? Menu = null,
    IReadOnlyList<Guid>? BrewMethodIds = null,
    ShopCoffeeShelfChange? CoffeeShelf = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? Tags { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? Roasters { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? Equipments { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? BrewMethods { get; init; }
}
