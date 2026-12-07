using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Moderation.Domain.Aggregates;
using CoffeePeek.Moderation.Application.Mapper;
using CoffeePeek.Shared.Kernel.Options;
namespace CoffeePeek.Moderation.Application.Tests.Mapper;
public sealed class CoffeeWaveMappingTests
{
    [Theory]
    [InlineData(null)] [InlineData(2)] [InlineData(3)]
    public void ModerationReadAndApprovalSnapshotPreserveWave(int? wave)
    {
        var shop = ModerationShop.Create("Cafe", null, Guid.NewGuid(), null);
        shop.SetCoffeeWave(wave);
        var mapper = MapsterConfiguration.CreateMapper(new MediaPublicUrlOptions());
        Assert.Equal(wave, mapper.Map<ModerationShopDto>(shop).CoffeeWave);
        Assert.Equal(wave, mapper.Map<ShopDto>(shop).CoffeeWave);
    }
}
