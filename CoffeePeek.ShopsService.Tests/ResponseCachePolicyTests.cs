using CoffeePeek.ShopsService.Controllers;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;

namespace CoffeePeek.ShopsService.Tests;

public class ResponseCachePolicyTests
{
    // Two minutes, as for the coffee catalog and discovery: an admin edit reaches clients within that time.
    [Theory]
    [InlineData(typeof(CatalogsController), nameof(CatalogsController.GetCities))]
    [InlineData(typeof(CatalogsController), nameof(CatalogsController.GetBeans))]
    [InlineData(typeof(CatalogsController), nameof(CatalogsController.GetEquipment))]
    [InlineData(typeof(CatalogsController), nameof(CatalogsController.GetBrewMethods))]
    [InlineData(typeof(CatalogsController), nameof(CatalogsController.GetShopTags))]
    [InlineData(typeof(MenuController), nameof(MenuController.GetDrinks))]
    [InlineData(typeof(DrinkCatalogController), nameof(DrinkCatalogController.GetDrinks))]
    public void SharedCatalogs_AreCachedForTwoMinutes(Type controllerType, string actionName)
    {
        var attribute = GetEffectiveAttribute(controllerType, actionName);

        attribute.NoStore.Should().BeFalse();
        attribute.Duration.Should().Be(120);
        attribute.Location.Should().Be(ResponseCacheLocation.Any);
    }

    [Theory]
    [InlineData(typeof(PublicStatsController), nameof(PublicStatsController.GetStats))]
    [InlineData(typeof(AppDownloadsController), nameof(AppDownloadsController.Get))]
    [InlineData(typeof(AppDownloadsController), nameof(AppDownloadsController.GetVersion))]
    [InlineData(typeof(DrinkCatalogController), nameof(DrinkCatalogController.GetAdminDrinks))]
    [InlineData(typeof(DrinkCatalogController), nameof(DrinkCatalogController.Create))]
    [InlineData(typeof(DrinkCatalogController), nameof(DrinkCatalogController.Update))]
    public void MutableEndpoints_DoNotAllowHttpResponseCaching(Type controllerType, string actionName)
    {
        var attribute = GetEffectiveAttribute(controllerType, actionName);

        attribute.NoStore.Should().BeTrue();
        attribute.Location.Should().Be(ResponseCacheLocation.None);
    }

    private static ResponseCacheAttribute GetEffectiveAttribute(Type controllerType, string actionName)
    {
        var method = controllerType.GetMethod(actionName);
        method.Should().NotBeNull();

        var attributes = method!
            .GetCustomAttributes(typeof(ResponseCacheAttribute), inherit: true)
            .Cast<ResponseCacheAttribute>()
            .ToArray();
        return attributes.Length == 1
            ? attributes[0]
            : GetResponseCacheAttribute(controllerType);
    }

    private static ResponseCacheAttribute GetResponseCacheAttribute(Type controllerType) =>
        controllerType
            .GetCustomAttributes(typeof(ResponseCacheAttribute), inherit: true)
            .Cast<ResponseCacheAttribute>()
            .Single();
}
