using System.ComponentModel.DataAnnotations;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.ShopsService.Controllers.Admin;

namespace CoffeePeek.ShopsService.Tests;

public sealed class AdminShopListRequestTests
{
    public static IEnumerable<object[]> InvalidRequests() => [
        [new AdminCoffeeShopListRequest { Page = 0 }],
        [new AdminCoffeeShopListRequest { PageSize = 101 }],
        [new AdminCoffeeShopListRequest { Page = int.MaxValue, PageSize = 100 }],
        [new AdminCoffeeShopListRequest { SortBy = "unknown" }],
        [new AdminCoffeeShopListRequest { SortDirection = "sideways" }],
        [new AdminCoffeeShopListRequest { MinRating = 6 }],
        [new AdminCoffeeShopListRequest { MinCompleteness = 101 }],
        [new AdminCoffeeShopListRequest { Latitude = 91, Longitude = 0 }],
        [new AdminCoffeeShopListRequest { Latitude = 1 }],
        [new AdminCoffeeShopListRequest { RadiusKm = 2 }],
        [new AdminCoffeeShopListRequest { SortBy = "distance" }],
        [new AdminCoffeeShopListRequest { Latitude = 0, Longitude = 0, RadiusKm = 0 }],
        [new AdminCoffeeShopListRequest { Latitude = 0, Longitude = 0, RadiusKm = 101 }],
        [new AdminCoffeeShopListRequest { EquipmentIds = [Guid.Empty] }],
        [new AdminCoffeeShopListRequest { Type = (CoffeeFocusType)99 }]
    ];

    [Theory, MemberData(nameof(InvalidRequests))]
    public void InvalidFiltersAreRejectedByEndpointModelValidation(AdminCoffeeShopListRequest request)
    {
        Assert.False(Validator.TryValidateObject(request, new ValidationContext(request), [], true));
    }

    [Fact]
    public void ValidFiltersPreserveServerAssignedViewerAndAllQueryFields()
    {
        var viewer = Guid.NewGuid(); var city = Guid.NewGuid(); var bean = Guid.NewGuid();
        var request = new AdminCoffeeShopListRequest {
            CityId = city, Type = CoffeeFocusType.Specialty, PriceRange = PriceRange.Cheap,
            BeanIds = [bean], MinRating = 4, MinCompleteness = 70, IsHidden = false, IsOpen = true,
            Latitude = 53.9m, Longitude = 27.56m, RadiusKm = 3, FavoritesOnly = true, SortBy = "distance", SortDirection = "asc"
        };
        Assert.True(Validator.TryValidateObject(request, new ValidationContext(request), [], true));
        var options = request.ToOptions(viewer);
        Assert.Equal(viewer, options.ViewerUserId);
        Assert.Equal(city, options.CityId); Assert.Equal([bean], options.BeanIds);
        Assert.Equal(4m, options.MinRating); Assert.Equal(70, options.MinCompleteness);
        Assert.Equal("distance", options.SortBy); Assert.Equal("asc", options.SortDirection);
        Assert.Null(typeof(AdminCoffeeShopListRequest).GetProperty("ViewerUserId"));
    }

    [Fact]
    public void AnyPositiveRadiusUpToThePublicLimitIsAccepted()
    {
        var request = new AdminCoffeeShopListRequest {
            Latitude = 0, Longitude = 0, RadiusKm = .0001m
        };
        Assert.True(Validator.TryValidateObject(request, new ValidationContext(request), [], true));
    }
}
