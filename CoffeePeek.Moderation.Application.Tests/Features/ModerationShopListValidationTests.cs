using System.ComponentModel.DataAnnotations;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Moderation.Application.Features.Shop.GetAllModerationShops;

namespace CoffeePeek.Moderation.Application.Tests.Features;

public sealed class ModerationShopListValidationTests
{
    [Fact]
    public void DefaultsAndCompleteFilters_AreValid()
    {
        Assert.Empty(Validate(new()));
        Assert.Empty(Validate(new GetAllModerationShopsQuery(Type: CoffeeShopType.Specialty)
        {
            CityId = Guid.NewGuid(), PriceRange = PriceRange.Moderate,
            EquipmentIds = [Guid.NewGuid()], BeanIds = [Guid.NewGuid()], RoasterIds = [Guid.NewGuid()], BrewMethodIds = [Guid.NewGuid()],
            Latitude = 53.9m, Longitude = 27.5m, RadiusKm = 3, SortBy = "distance", SortDirection = "asc", MinCompleteness = 80
        }));
    }

    [Fact]
    public void InvalidRangesEnumsIdentifiersAndSort_AreRejected()
    {
        var invalid = new GetAllModerationShopsQuery(Page: 0, PageSize: 101, Status: (ModerationStatus)99, Type: (CoffeeShopType)99)
        {
            CityId = Guid.Empty, PriceRange = (PriceRange)99, EquipmentIds = [Guid.Empty],
            Latitude = 91, Longitude = 181, RadiusKm = 101, MinCompleteness = -1,
            SortBy = "DROP TABLE", SortDirection = "sideways"
        };
        var members = Validate(invalid).SelectMany(r => r.MemberNames).ToHashSet();
        foreach (var member in new[] { "Page", "PageSize", "Status", "Type", "CityId", "PriceRange", "EquipmentIds", "Latitude", "Longitude", "RadiusKm", "MinCompleteness", "SortBy", "SortDirection" })
            Assert.Contains(member, members);
    }

    [Theory]
    [InlineData("distance", null, null, null)]
    [InlineData("createdAtUtc", 3, null, null)]
    [InlineData("createdAtUtc", null, 53.9, null)]
    public void GeoFilteringRequiresACompleteOrigin(string sort, int? radius, double? latitude, double? longitude)
    {
        Assert.NotEmpty(Validate(new GetAllModerationShopsQuery
        {
            SortBy = sort, RadiusKm = radius,
            Latitude = latitude.HasValue ? (decimal)latitude.Value : null,
            Longitude = longitude.HasValue ? (decimal)longitude.Value : null
        }));
    }

    private static ValidationResult[] Validate(GetAllModerationShopsQuery query) => query.Validate(new(query)).ToArray();
}
