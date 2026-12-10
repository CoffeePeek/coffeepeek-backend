namespace CoffeePeek.Shops.Application.Features.CoffeeCatalog;

public sealed class RoasterCoffeeShelfOptions
{
    public string DefaultCurrency { get; set; } = "BYN";
    public Dictionary<Guid, string> PreferredCurrencies { get; set; } = [];
}
