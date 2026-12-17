using CoffeePeek.Moderation.Domain.Aggregates.Enums;

namespace CoffeePeek.Moderation.Application.Abstractions;

public sealed record ModerationShopListOptions
{
    public Guid? CityId { get; init; }
    public int? CoffeeWave { get; init; }
    public PriceRange? PriceRange { get; init; }
    public Guid[] EquipmentIds { get; init; } = [];
    public Guid[] BeanIds { get; init; } = [];
    public Guid[] RoasterIds { get; init; } = [];
    public Guid[] BrewMethodIds { get; init; } = [];
    public bool? IsOpen { get; init; }
    public bool? IsNew { get; init; }
    public decimal? Latitude { get; init; }
    public decimal? Longitude { get; init; }
    public decimal? RadiusKm { get; init; }
    public bool? HasPhotos { get; init; }
    public int? MinCompleteness { get; init; }
    public string SortBy { get; init; } = "createdAtUtc";
    public string SortDirection { get; init; } = "desc";
}
