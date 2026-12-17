using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Moderation.Application.Mapper;
using CoffeePeek.Moderation.Domain.Aggregates;
using CoffeePeek.Moderation.Domain.Aggregates.Enums;
using CoffeePeek.Moderation.Domain.Common.Enums;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Testing;
using CoffeeShop.Moderation.Persistence.Repositories;

namespace CoffeePeek.ModerationService.Tests;

[Trait("Category", LivePostgresServer.Category)]
public sealed class ModerationShopListLiveTests : IClassFixture<GeocodingLiveDatabase>
{
    private readonly GeocodingLiveDatabase _fixture;

    public ModerationShopListLiveTests(GeocodingLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        _fixture = fixture;
    }

    [Fact]
    public async Task RichFiltersAndCompletenessSort_RunInPostgresBeforePaging_WithLiteralSearchAndAuthorIsolation()
    {
        var ct = TestContext.Current.CancellationToken;
        var city = Guid.NewGuid(); var author = Guid.NewGuid();
        var equipment = Guid.NewGuid(); var bean = Guid.NewGuid(); var roaster = Guid.NewGuid(); var method = Guid.NewGuid();
        var closeRich = Shop("Ёлка100%", city, author, 53.9001m, true);
        var farther = Shop("Елка100%", city, author, 53.902m, false);
        var outsideRadius = Shop("Елка100%", city, author, 54.9m, true);
        var wildcardMismatch = Shop("Елка100X", city, author, 53.9m, true);
        var otherAuthor = Shop("Елка100%", city, Guid.NewGuid(), 53.9m, true);
        var otherCity = Shop("Елка100%", Guid.NewGuid(), author, 53.9m, true);
        await using (var seed = _fixture.Context())
        {
            seed.AddRange(closeRich, farther, outsideRadius, wildcardMismatch, otherAuthor, otherCity);
            await seed.SaveChangesAsync(ct);
        }

        var options = new ModerationShopListOptions
        {
            CityId = city, PriceRange = PriceRange.Moderate, EquipmentIds = [equipment], BeanIds = [bean],
            RoasterIds = [roaster], BrewMethodIds = [method], IsOpen = true, IsNew = true, HasPhotos = true,
            Latitude = 53.9m, Longitude = 27.5m, RadiusKm = 3, MinCompleteness = 60,
            SortBy = "dataCompletenessScore", SortDirection = "desc"
        };
        await using var db = _fixture.Context();
        var repository = new QueryModerationShopRepository(db);
        var first = await repository.GetPagedForReviewAsync(1, 1, ModerationStatus.Pending, "елка100%", CoffeeFocus.Specialty, author, ct, options);
        var second = await repository.GetPagedForReviewAsync(2, 1, ModerationStatus.Pending, "елка100%", CoffeeFocus.Specialty, author, ct, options);
        Assert.Equal(2, first.TotalCount);
        Assert.Equal(2, second.TotalCount);
        Assert.Equal(closeRich.Id, Assert.Single(first.Items).Id);
        Assert.Equal(farther.Id, Assert.Single(second.Items).Id);
        var mapper = MapsterConfiguration.CreateMapper(new MediaPublicUrlOptions { PublicEndpoint = "https://media.example.test" });
        Assert.Equal(80, mapper.Map<ModerationShopDto>(first.Items[0]).DataCompletenessScore);
        Assert.Equal(65, mapper.Map<ModerationShopDto>(second.Items[0]).DataCompletenessScore);
        var distance = await repository.GetPagedForReviewAsync(1, 1, ModerationStatus.Pending, "елка100%", CoffeeFocus.Specialty, author, ct,
            options with { SortBy = "distance", SortDirection = "desc" });
        Assert.Equal(farther.Id, Assert.Single(distance.Items).Id);

        ModerationShop Shop(string name, Guid shopCity, Guid shopAuthor, decimal latitude, bool contact)
        {
            var shop = ModerationShop.Create(name, shopAuthor, shopCity, "Complete submission", CoffeeFocus.Specialty);
            shop.SetLocation(new("Main street", latitude, 27.5m));
            shop.AddPriceRange(PriceRange.Moderate);
            shop.AddPhoto("photo.jpg", "image/jpeg", $"shops/{shop.Id}/photo", 10);
            shop.AttachMenuPhotos([("menu.jpg", "image/jpeg", $"menus/{shop.Id}/menu", 10)], DateTime.UtcNow);
            shop.UpdateRelations([equipment], [bean], [roaster], [method]);
            shop.UpdateSchedules([(DateTime.UtcNow.DayOfWeek, false, new List<(TimeSpan, TimeSpan)> { (TimeSpan.Zero, TimeSpan.FromDays(1)) })]);
            if (contact) shop.UpdateContacts("+375291234567", "https://instagram.com/example", null, "https://example.test");
            return shop;
        }
    }

    [Theory]
    [InlineData("asc")]
    [InlineData("desc")]
    public async Task GeoNullsRemainLast_AndNameOrderingIsGlobalAcrossPages(string direction)
    {
        var ct = TestContext.Current.CancellationToken;
        var city = Guid.NewGuid();
        var alpha = ModerationShop.Create("Alpha", null, city, null);
        alpha.SetLocation(new("Alpha street", 53.901m, 27.5m));
        var zulu = ModerationShop.Create("Zulu", null, city, null);
        zulu.SetLocation(new("Zulu street", 53.91m, 27.5m));
        var missing = ModerationShop.Create("Missing", null, city, null);
        await using (var seed = _fixture.Context())
        {
            seed.AddRange(missing, zulu, alpha);
            await seed.SaveChangesAsync(ct);
        }
        await using var db = _fixture.Context();
        var repository = new QueryModerationShopRepository(db);
        var geo = new ModerationShopListOptions { CityId = city, SortBy = "distance", SortDirection = direction, Latitude = 53.9m, Longitude = 27.5m };
        var first = await repository.GetPagedForReviewAsync(1, 1, null, null, null, ct: ct, options: geo);
        var third = await repository.GetPagedForReviewAsync(3, 1, null, null, null, ct: ct, options: geo);
        Assert.Equal(3, first.TotalCount);
        Assert.Equal(direction == "asc" ? alpha.Id : zulu.Id, Assert.Single(first.Items).Id);
        Assert.Equal(missing.Id, Assert.Single(third.Items).Id);
        var names = geo with { SortBy = "name" };
        var nameFirst = await repository.GetPagedForReviewAsync(1, 1, null, null, null, ct: ct, options: names);
        Assert.Equal(direction == "asc" ? alpha.Id : zulu.Id, Assert.Single(nameFirst.Items).Id);
    }
}
