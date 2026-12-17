namespace CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;

/// <summary>Administrative read filters. Viewer identity is assigned by the authenticated endpoint.</summary>
public sealed record AdminCoffeeShopListOptions
{
    public Guid? CityId { get; init; }
    public CoffeeFocusType? Type { get; init; }
    public int? CoffeeWave { get; init; }
    public PriceRange? PriceRange { get; init; }
    public Guid[] EquipmentIds { get; init; } = [];
    public Guid[] BeanIds { get; init; } = [];
    public Guid[] RoasterIds { get; init; } = [];
    public Guid[] BrewMethodIds { get; init; } = [];
    public Guid[] TagIds { get; init; } = [];
    public bool? IsOpen { get; init; }
    public bool? IsNew { get; init; }
    public bool? HasPhotos { get; init; }
    public bool? IsHidden { get; init; }
    public int? MinCompleteness { get; init; }
    public decimal? MinRating { get; init; }
    public bool FavoritesOnly { get; init; }
    public bool VisitedOnly { get; init; }
    public Guid? ViewerUserId { get; init; }
    public decimal? Latitude { get; init; }
    public decimal? Longitude { get; init; }
    public decimal? RadiusKm { get; init; }
    public string SortBy { get; init; } = "createdAtUtc";
    public string SortDirection { get; init; } = "desc";
}
