namespace CoffeePeek.ShopsService.Controllers;

public sealed record OwnerShopCatalogsDto(
    OwnerCatalogOption[] Cities,
    OwnerEquipmentOption[] Equipments,
    OwnerCatalogOption[] Beans,
    OwnerCatalogOption[] Roasters,
    OwnerCatalogOption[] BrewMethods,
    OwnerShopTagOption[] Tags);
