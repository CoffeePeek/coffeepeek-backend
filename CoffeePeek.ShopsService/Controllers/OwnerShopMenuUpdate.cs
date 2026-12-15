using CoffeePeek.Contract.Dtos.Menu;

namespace CoffeePeek.ShopsService.Controllers;

public record OwnerShopMenuUpdate(
    IReadOnlyList<UpdateShopMenuItemRequest>? Items = null,
    IReadOnlyList<string>? OrderedSlugs = null);
