using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shared.Kernel.Exceptions;
namespace CoffeePeek.Shops.Domain.Tests.Aggregates.CoffeeShopAggregate;
public sealed class CoffeeWaveTests
{
    [Theory]
    [InlineData(null)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public void WaveAcceptsKnownValuesAndExplicitUnknown(int? wave)
    {
        var shop = new CoffeeShop(null, "Cafe", null, PriceRange.Moderate, Guid.NewGuid());
        shop.SetCoffeeWave(wave);
        Assert.Equal(wave, shop.CoffeeWave);
    }
    [Theory]
    [InlineData(-1)] [InlineData(0)] [InlineData(5)]
    public void InvalidWaveDoesNotReplaceExistingValue(int wave)
    {
        var shop = new CoffeeShop(null, "Cafe", null, PriceRange.Moderate, Guid.NewGuid());
        shop.SetCoffeeWave(3);
        Assert.Throws<DomainException>(() => shop.SetCoffeeWave(wave));
        Assert.Equal(3, shop.CoffeeWave);
    }
}
