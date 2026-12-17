using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.ShopsService.Controllers.Admin;
namespace CoffeePeek.ShopsService.Tests;
public sealed class CoffeeWaveContractTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    [Theory]
    [InlineData("{}", false, null)]
    [InlineData("{\"coffeeWave\":null}", true, null)]
    [InlineData("{\"coffeeWave\":3}", true, 3)]
    public void RequestsDistinguishOmittedAndExplicitNull(string json, bool supplied, int? wave)
    {
        var admin = JsonSerializer.Deserialize<UpdateAdminCoffeeShopRequest>(json, Json)!;
        var moderation = JsonSerializer.Deserialize<ModerationShopDto>(json, Json)!;
        Assert.Equal(supplied, admin.CoffeeWaveSpecified);
        Assert.Equal(wave, admin.CoffeeWave);
        Assert.Equal(supplied, moderation.CoffeeWaveSpecified);
        Assert.Equal(wave, moderation.CoffeeWave);
        Assert.DoesNotContain("coffeeWaveSpecified", JsonSerializer.Serialize(admin, Json));
        Assert.DoesNotContain("coffeeWaveSpecified", JsonSerializer.Serialize(moderation, Json));
    }
    [Theory]
    [InlineData(0)] [InlineData(5)]
    public void AdminFilterRejectsValuesOutsideKnownWaves(int wave)
    {
        var request = new AdminCoffeeShopListRequest { CoffeeWave = wave };
        var results = new List<ValidationResult>();
        Assert.False(Validator.TryValidateObject(request, new ValidationContext(request), results, true));
        Assert.Contains(results, r => r.MemberNames.Contains("CoffeeWave"));
    }
}
