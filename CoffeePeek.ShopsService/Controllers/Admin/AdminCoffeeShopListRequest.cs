using System.ComponentModel.DataAnnotations;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;

namespace CoffeePeek.ShopsService.Controllers.Admin;

public sealed class AdminCoffeeShopListRequest : IValidatableObject
{
    [Range(1, int.MaxValue)] public int Page { get; init; } = 1;
    [Range(1, 100)] public int PageSize { get; init; } = 20;
    [StringLength(100)] public string? Search { get; init; }
    [EnumDataType(typeof(CoffeeShopStatus))] public CoffeeShopStatus? Status { get; init; }
    public bool? ImportedFromFile { get; init; }
    [Range(1, 4)] public int? CoffeeWave { get; init; }
    public Guid? CityId { get; init; }
    [EnumDataType(typeof(CoffeeFocusType))] public CoffeeFocusType? Type { get; init; }
    [EnumDataType(typeof(PriceRange))] public PriceRange? PriceRange { get; init; }
    [MaxLength(30)] public Guid[] EquipmentIds { get; init; } = [];
    [MaxLength(30)] public Guid[] BeanIds { get; init; } = [];
    [MaxLength(30)] public Guid[] RoasterIds { get; init; } = [];
    [MaxLength(30)] public Guid[] BrewMethodIds { get; init; } = [];
    [MaxLength(30)] public Guid[] TagIds { get; init; } = [];
    public bool? IsOpen { get; init; }
    public bool? IsNew { get; init; }
    public bool? HasPhotos { get; init; }
    public bool? IsHidden { get; init; }
    [Range(0, 100)] public int? MinCompleteness { get; init; }
    [Range(typeof(decimal), "0", "5")] public decimal? MinRating { get; init; }
    public bool FavoritesOnly { get; init; }
    public bool VisitedOnly { get; init; }
    [Range(typeof(decimal), "-90", "90")] public decimal? Latitude { get; init; }
    [Range(typeof(decimal), "-180", "180")] public decimal? Longitude { get; init; }
    public decimal? RadiusKm { get; init; }
    [Required, RegularExpression("^(name|coffeeFocus|dataCompletenessScore|status|createdAtUtc|rating|distance)$")]
    public string SortBy { get; init; } = "createdAtUtc";
    [Required, RegularExpression("^(asc|desc)$")] public string SortDirection { get; init; } = "desc";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (((long)Page - 1) * PageSize > int.MaxValue)
            yield return new("Pagination offset is too large.", [nameof(Page)]);
        if (RadiusKm is <= 0 or > 100)
            yield return new("Radius must be positive and at most 100 km.", [nameof(RadiusKm)]);
        if (Latitude.HasValue != Longitude.HasValue)
            yield return new("Latitude and longitude must be supplied together.", [nameof(Latitude), nameof(Longitude)]);
        if ((RadiusKm.HasValue || SortBy == "distance") && (!Latitude.HasValue || !Longitude.HasValue))
            yield return new("Distance filtering or sorting requires latitude and longitude.", [nameof(Latitude), nameof(Longitude)]);
        if (CityId == Guid.Empty)
            yield return new("CityId must be a nonempty identifier.", [nameof(CityId)]);
        foreach (var (name, values) in new[] {
            (nameof(EquipmentIds), EquipmentIds), (nameof(BeanIds), BeanIds), (nameof(RoasterIds), RoasterIds),
            (nameof(BrewMethodIds), BrewMethodIds), (nameof(TagIds), TagIds) })
            if (values is null || values.Contains(Guid.Empty))
                yield return new("Catalog identifiers must be nonempty.", [name]);
    }

    public AdminCoffeeShopListOptions ToOptions(Guid? viewerUserId) => new()
    {
        CityId = CityId, Type = Type, CoffeeWave = CoffeeWave, PriceRange = PriceRange,
        EquipmentIds = EquipmentIds, BeanIds = BeanIds, RoasterIds = RoasterIds,
        BrewMethodIds = BrewMethodIds, TagIds = TagIds,
        IsOpen = IsOpen, IsNew = IsNew, HasPhotos = HasPhotos, IsHidden = IsHidden,
        MinCompleteness = MinCompleteness, MinRating = MinRating,
        FavoritesOnly = FavoritesOnly, VisitedOnly = VisitedOnly, ViewerUserId = viewerUserId,
        Latitude = Latitude, Longitude = Longitude, RadiusKm = RadiusKm,
        SortBy = SortBy, SortDirection = SortDirection
    };
}
