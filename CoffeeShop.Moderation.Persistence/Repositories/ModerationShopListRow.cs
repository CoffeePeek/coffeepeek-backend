using CoffeePeek.Moderation.Domain.Aggregates;

namespace CoffeeShop.Moderation.Persistence.Repositories;

internal sealed class ModerationShopListRow
{
    public ModerationShop Shop { get; set; } = null!;
    public int Completeness { get; set; }
    public double? Distance { get; set; }
}
