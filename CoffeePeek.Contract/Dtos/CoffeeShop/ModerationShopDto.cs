using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using CoffeePeek.Contract.Dtos.Contact;
using CoffeePeek.Contract.Dtos.Menu;
using CoffeePeek.Contract.Dtos.Schedule;
using CoffeePeek.Contract.Enums;

namespace CoffeePeek.Contract.Dtos.CoffeeShop;

#nullable enable

public class ModerationShopDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = null!;
    public DateTime CreatedAtUtc { get; set; }
    public string? Address { get; set; } = null!;
    public bool AddressIsValidated { get; set; }
    public string? Description { get; set; }
    public PriceRange PriceRange { get; set; }
    public CoffeeShopType? Type { get; set; }
    private int? _coffeeWave;
    [Range(1, 4)]
    public int? CoffeeWave
    {
        get => _coffeeWave;
        set { _coffeeWave = value; CoffeeWaveSpecified = true; }
    }
    [JsonIgnore]
    public bool CoffeeWaveSpecified { get; private set; }
    public Guid? CityId { get; set; }
    public Guid? UserId { get; set; }
    public ModerationStatus ModerationStatus { get; set; }

    /// <summary>Moderator's rejection reason; null unless rejected.</summary>
    public string? RejectedReason { get; set; }

    /// <summary>Id of the published Shops-service coffee shop; null until approval completes.</summary>
    public Guid? PublishedShopId { get; set; }

    public ShopContactDto? ShopContact { get; set; }
    public List<ScheduleDto> Schedules { get; set; }
    public List<Guid> EquipmentIds { get; set; }
    public List<Guid> CoffeeBeanIds { get; set; }
    public List<Guid> RoasterIds { get; set; }
    public List<Guid> BrewMethodIds { get; set; }
    public List<ShortPhotoMetadataDto> ShopPhotos { get; set; }
    public ShopMenuDto? Menu { get; set; }
    public int DataCompletenessScore { get; set; }
}
