using CoffeePeek.Contract.Dtos.CheckIns;
using CoffeePeek.Contract.Dtos.Contact;
using CoffeePeek.Contract.Dtos.Menu;
using CoffeePeek.Contract.Dtos.Schedule;
using CoffeePeek.Contract.Dtos.Shop;
using CoffeePeek.Contract.Enums;

namespace CoffeePeek.Contract.Dtos.CoffeeShop;

public record ShopDto
{
    public Guid Id { get; set; }
    public Guid CityId { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public PhotoMetadataDto[] Photos { get; set; }

    public decimal Rating { get; set; }
    public int CheckInCount { get; set; }
    public UnifiedCheckInDto[] CheckIns { get; set; }

    public bool IsVisited { get; init; }
    public bool IsNew { get; init; }
    public bool? IsOpen { get; init; }
    public int DataCompletenessScore { get; set; }

    public PriceRange PriceRange { get; set; }
    public CoffeeShopType? Type { get; set; }
    public int? CoffeeWave { get; set; }

    public LocationDto? Location { get; set; }
    public CoffeeBeansDto[]? CoffeeBeans { get; set; }
    public RoasterDto[]? Roasters { get; set; }
    public EquipmentDto[]? Equipments { get; set; }
    public BrewMethodDto[]? BrewMethods { get; set; }
    public ShopContactDto? ShopContact { get; set; }
    public ScheduleDto[]? Schedules { get; set; }
    public ShopMenuDto? Menu { get; set; }
    /// <summary>The menu's files as they were uploaded. Null in events published before this field existed.</summary>
    public ShopMenuPhotoSnapshot[]? MenuFiles { get; set; }
}
