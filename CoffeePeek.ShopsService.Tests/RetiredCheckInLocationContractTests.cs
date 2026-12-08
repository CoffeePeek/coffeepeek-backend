using System.Text.Json;
using CoffeePeek.Contract.Dtos.CheckIns;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Dtos.PublicAddresses;
using CoffeePeek.Shops.Application.Features.CheckIn;
using CoffeePeek.ShopsService.Controllers;
using CheckIn = CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate.CheckIn;

namespace CoffeePeek.ShopsService.Tests;

public sealed class RetiredCheckInLocationContractTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public void CreatingAndReadingCheckInDoesNotRequireOrReturnGeoProof()
    {
        var json = """
            {"coffeeShopSlug":"test-cafe","visitedAt":"2026-01-01T10:00:00Z",
             "location":{"latitude":"obsolete-invalid-input","accuracyMeters":-1}}
            """;
        var request = JsonSerializer.Deserialize<PublicCreateUnifiedCheckInRequest>(json, Json)!;
        Assert.Equal("test-cafe", request.CoffeeShopSlug);
        Assert.DoesNotContain("location", JsonSerializer.Serialize(request, Json));
        Assert.Null(typeof(CreateUnifiedCheckInRequest).GetProperty("Location"));

        var checkIn = CheckIn.CreateUnified(Guid.NewGuid(), Guid.NewGuid(), "author", "visit", null,
            DateTime.UtcNow.AddMinutes(-1));
        var dto = CheckInMapping.ToDto(checkIn);
        var response = JsonSerializer.Serialize(dto, Json);
        Assert.DoesNotContain("leaderboard", response, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("latitude", response, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("helpfulCount", response);
        Assert.Null(typeof(CheckIn).GetMethod("VerifyLocation"));
    }

    [Theory]
    [InlineData(typeof(UnifiedCheckInDto))]
    [InlineData(typeof(PublicCheckInDto))]
    [InlineData(typeof(ModerationReviewDto))]
    public void ReadContractsContainNoRetiredLeaderboardOrGeoProofFields(Type contract)
    {
        var retired = new[] { "CountsForLeaderboard", "LeaderboardStatus", "LeaderboardGeoStatus",
            "ShopDistanceMeters", "LocationAccuracyMeters", "LocationCapturedAtUtc", "LeaderboardOverride", "LeaderboardReason" };
        Assert.DoesNotContain(contract.GetProperties(), property => retired.Contains(property.Name));
    }
}
