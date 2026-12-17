using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Application.Features.CoffeeCatalog;

public sealed class CoffeeShelfChangedException()
    : BaseException("Coffee shelf changed; reload the first page.", "coffee_shelf_changed", 409);
