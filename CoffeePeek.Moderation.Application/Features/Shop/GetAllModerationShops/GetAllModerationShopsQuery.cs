using System.ComponentModel.DataAnnotations;
using CoffeePeek.Contract.Enums;

namespace CoffeePeek.Moderation.Application.Features.Shop.GetAllModerationShops;

public record GetAllModerationShopsQuery(
    [Range(1, int.MaxValue)] int Page = 1,
    [Range(1, 100)] int PageSize = 20,
    ModerationStatus? Status = null,
    CoffeeShopType? Type = null,
    [StringLength(100)] string? Search = null,
    Guid? UserId = null) : IValidatableObject
{
    public Guid? CityId { get; init; }
    [Range(1, 4)] public int? CoffeeWave { get; init; }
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

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Page < 1) yield return Error(nameof(Page), "Page must be positive.");
        if (PageSize is < 1 or > 100) yield return Error(nameof(PageSize), "Page size must be between 1 and 100.");
        if (((long)Page - 1) * PageSize > int.MaxValue) yield return Error(nameof(Page), "Requested page exceeds the supported offset.");
        if (Search?.Length > 100) yield return Error(nameof(Search), "Search must contain at most 100 characters.");
        if (Status.HasValue && !Enum.IsDefined(Status.Value)) yield return Error(nameof(Status), "Unknown moderation status.");
        if (Type.HasValue && !Enum.IsDefined(Type.Value)) yield return Error(nameof(Type), "Unknown coffee shop type.");
        if (CoffeeWave is < 1 or > 4) yield return Error(nameof(CoffeeWave), "Coffee wave must be between 1 and 4.");
        if (PriceRange.HasValue && !Enum.IsDefined(PriceRange.Value)) yield return Error(nameof(PriceRange), "Unknown price range.");
        if (CityId == Guid.Empty) yield return Error(nameof(CityId), "City must be a nonempty identifier.");
        if (Latitude is < -90 or > 90) yield return Error(nameof(Latitude), "Latitude must be between -90 and 90.");
        if (Longitude is < -180 or > 180) yield return Error(nameof(Longitude), "Longitude must be between -180 and 180.");
        if (Latitude.HasValue != Longitude.HasValue) yield return Error(nameof(Longitude), "Both latitude and longitude are required.");
        if (RadiusKm is <= 0 or > 100) yield return Error(nameof(RadiusKm), "Radius must be greater than zero and at most 100 km.");
        if ((RadiusKm.HasValue || SortBy == "distance") && (!Latitude.HasValue || !Longitude.HasValue))
            yield return Error(nameof(Latitude), "Coordinates are required for radius filtering and distance sorting.");
        if (MinCompleteness is < 0 or > 100) yield return Error(nameof(MinCompleteness), "Completeness must be between 0 and 100.");
        if (SortBy is not ("name" or "address" or "description" or "dataCompletenessScore" or "status" or "createdAtUtc" or "distance"))
            yield return Error(nameof(SortBy), "Unknown sort field.");
        if (SortDirection is not ("asc" or "desc")) yield return Error(nameof(SortDirection), "Sort direction must be asc or desc.");
        foreach (var (name, values) in new[]
        {
            (nameof(EquipmentIds), EquipmentIds), (nameof(BeanIds), BeanIds),
            (nameof(RoasterIds), RoasterIds), (nameof(BrewMethodIds), BrewMethodIds)
        })
        {
            if (values is null || values.Length > 30 || values.Contains(Guid.Empty))
                yield return Error(name, "Choose at most 30 nonempty identifiers.");
        }
    }

    private static ValidationResult Error(string name, string message) => new(message, [name]);
}
