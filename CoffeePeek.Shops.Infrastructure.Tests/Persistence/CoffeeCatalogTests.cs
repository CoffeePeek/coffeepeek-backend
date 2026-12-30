using System.Text.Json;
using CoffeePeek.Contract.Dtos.Coffee;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shops.Application.Features.CoffeeCatalog;
using CoffeePeek.Shops.Application.PublicAddresses;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeProductAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Persistance.CoffeeCatalog;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace CoffeePeek.Shops.Infrastructure.Tests.Persistence;

public class CoffeeCatalogTests
{
    [Fact]
    public async Task Lists_PutSpecialPrefixesLast_BeforeStablePagination()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var roaster = new Roaster("Roast"); roaster.SetPublicSlug("roast"); db.Roasters.Add(roaster);
        string[] names = ["_Underscore", "*Special", "\"Quoted", "#Hash", "☕ Blend", "Alpha", "Арабика", "7 Blend", "Ёлка", "Éthiopie", "Alpha"];
        var products = names.Select((name, i) =>
        {
            var product = new CoffeeProduct(roaster.Id, new(name, null, "roasted_beans", "whole_beans", "unknown",
                null, null, null, null, null, [], [], [], []));
            product.SetPublicSlug($"coffee-{i}"); product.SetStatus(CoffeePublicationStatus.Published);
            return product;
        }).ToArray();
        db.CoffeeProducts.AddRange(products);
        var draft = new CoffeeProduct(roaster.Id, new("A draft", null, "roasted_beans", "whole_beans", "unknown",
            null, null, null, null, null, [], [], [], []));
        var archived = new CoffeeProduct(roaster.Id, new("A archived", null, "roasted_beans", "whole_beans", "unknown",
            null, null, null, null, null, [], [], [], []));
        archived.SetStatus(CoffeePublicationStatus.Archived); db.CoffeeProducts.AddRange(draft, archived);
        await db.SaveChangesAsync(ct);
        var expectedPublic = products.OrderBy(p => !char.IsLetter(p.Name[0])).ThenBy(p => p.Name).ThenBy(p => p.Id).ToArray();
        var expectedAdmin = products.OrderBy(p => !char.IsLetterOrDigit(p.Name[0])).ThenBy(p => p.Name).ThenBy(p => p.Id).ToArray();
        var store = Store(db, roaster.Id);
        var publicSlugs = new List<string>(); var adminIds = new List<Guid>();
        for (var page = 1; page <= 4; page++)
        {
            var result = await store.ListAsync(new() { RoasterSlug = "roast", AvailableOnly = false, Page = page, PageSize = 3 }, ct);
            Assert.Equal(products.Length, result.TotalItems); Assert.Equal(4, result.TotalPages);
            publicSlugs.AddRange(result.Items.Select(p => p.Address.Slug));
            adminIds.AddRange((await store.AdminListAsync(page, 3, "Published", ct)).Items.Select(p => p.Id));
        }
        Assert.Equal(expectedPublic.Select(p => p.PublicSlug), publicSlugs);
        Assert.Equal(expectedAdmin.Select(p => p.Id), adminIds);
    }

    [Fact]
    public async Task PublicList_RanksFilledCoffeeBeforeSparseCoffee_AndNumberedNamesLast()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var roaster = new Roaster("Roast"); roaster.SetPublicSlug("roast"); db.Roasters.Add(roaster);
        CoffeeProduct Add(string name, string slug, bool filled)
        {
            var product = new CoffeeProduct(roaster.Id, new(name, filled ? "Description" : null,
                "roasted_beans", "whole_beans", "unknown", filled ? "washed" : null,
                filled ? "medium" : null, null, null, null, [], [], [], []));
            product.SetPublicSlug(slug); product.SetStatus(CoffeePublicationStatus.Published);
            db.CoffeeProducts.Add(product); return product;
        }
        Add("A Coffee", "a-coffee", false);
        Add("Z Coffee", "z-coffee", true);
        Add("7 Coffee", "7-coffee", true);
        await db.SaveChangesAsync(ct);

        var slugs = new List<string>();
        for (var page = 1; page <= 3; page++)
        {
            var result = await Store(db, roaster.Id).ListAsync(new()
            { RoasterSlug = "roast", Search = "Coffee", AvailableOnly = false, Page = page, PageSize = 1 }, ct);
            Assert.Equal(3, result.TotalItems);
            slugs.Add(Assert.Single(result.Items).Address.Slug);
        }
        Assert.Equal(new[] { "z-coffee", "a-coffee", "7-coffee" }, slugs);
    }

    [Fact]
    public async Task AllCapturedCatalogues_AreAcceptedByTheImportContract()
    {
        await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var ct = TestContext.Current.CancellationToken;
        await db.Database.EnsureCreatedAsync(ct);
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "CoffeeSnapshots"), "coffees.json", SearchOption.AllDirectories);
        Assert.Equal(15, files.Length);
        var mapping = new CoffeeImportOptions();
        var snapshots = new List<CoffeeSnapshotImportRequest>();
        foreach (var file in files)
        {
            var json = await File.ReadAllBytesAsync(file, ct);
            var snapshot = JsonSerializer.Deserialize<CoffeeSnapshotDto>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            var source = new Uri(snapshot.Source).IdnHost;
            mapping.Roasters[source] = new();
            foreach (var brand in snapshot.Products.Select(p => p.RoasterName!).Distinct())
            { var r = new Roaster(brand); db.Roasters.Add(r); mapping.Roasters[source][brand] = r.Id; }
            snapshots.Add(new() { SourceKey = source, SnapshotId = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(json)), Snapshot = snapshot });
        }
        await db.SaveChangesAsync(ct);
        var store = new CoffeeCatalogStore(db, Options.Create(new MediaPublicUrlOptions { PublicEndpoint = "https://media.example" }),
            Options.Create(mapping), Mock.Of<IPublicAddressService>(), NullLogger<CoffeeCatalogStore>.Instance);
        foreach (var snapshot in snapshots)
            Assert.Equal("Applied", (await store.ImportAsync(snapshot, ct)).Status);
        Assert.Equal(snapshots.Sum(s => s.Snapshot.Products.Length), await db.CoffeeProducts.CountAsync(ct));
        Assert.Equal(snapshots.Sum(s => s.Snapshot.Products.Sum(p => p.Variants.Length)), await db.Set<CoffeeVariant>().CountAsync(ct));
        Assert.All(await db.CoffeeProducts.ToArrayAsync(ct), p =>
        {
            Assert.Equal(CoffeePublicationStatus.Draft, p.Status);
            Assert.Contains(p.CaffeineCode, new[] { "regular", "decaf", "lowcaf" });
        });
    }

    [Fact]
    public async Task DailyImport_PreservesManualEditsTagsAndPhotos_AndPublishesOnlyReviewedCoffee()
    {
        await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        var r = new Roaster("Test roaster"); r.SetPublicSlug("test-roaster"); db.Roasters.Add(r); await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var store = Store(db, r.Id);
        var snapshot = Snapshot('a', DateTimeOffset.UtcNow.AddMinutes(-2));
        snapshot.Snapshot.Products[0].Origins[0].EvidenceField = "name";
        var first = await store.ImportAsync(snapshot, TestContext.Current.CancellationToken);
        var draft = (await store.AdminListAsync(1, 20, null, TestContext.Current.CancellationToken)).Items.Single();
        Assert.Null(await store.GetAsync(draft.Slug!, TestContext.Current.CancellationToken));
        Assert.Equal("Draft", draft.Status);
        Assert.Equal("CO", draft.Countries.Single().Code);
        Assert.Contains("https://media.example/", draft.Photos.Single().FullUrl);
        Assert.Contains("https://images.example/", draft.Photos.Single().Urls!.Card);
        var tag = await store.CreateTagAsync(new("decaf", "Есть декаф", null), TestContext.Current.CancellationToken);
        await store.SetRoasterTagsAsync(r.Id, [tag.Id], Guid.NewGuid(), TestContext.Current.CancellationToken);
        var edited = await store.EditAsync(draft.Id, new(draft.Content with { Name = "Ручное название" }, ["CO"],
            ["Name", "Countries", "Photos"], "Published", draft.Version), TestContext.Current.CancellationToken);
        Assert.NotNull(await store.GetAsync(draft.Slug!, TestContext.Current.CancellationToken));
        Assert.Equal(30m, draft.Variants.First(v => v.WeightGrams == 250).Price);

        var next = Snapshot('b', snapshot.Snapshot.CollectedAtUtc.AddMinutes(1));
        next.Snapshot.Products[0].SourceProductId = "changed-parent"; // Roast grouping follows stable native SKU.
        next.Snapshot.Products[0].Name = "Название с сайта";
        next.Snapshot.Products[0].Origins[0].CountryCode = "ET";
        next.Snapshot.Products[0].Origins[0].EvidenceField = "name";
        next.Snapshot.Products[0].Variants[0].Price = 31;
        next.Snapshot.Products[0].StoredPhotos = [];
        var second = await store.ImportAsync(next, TestContext.Current.CancellationToken);
        Assert.Equal(second.RunId, (await store.ImportAsync(next, TestContext.Current.CancellationToken)).RunId);
        Assert.Equal(1, await db.CoffeeProducts.CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(first.RunId, (await store.ImportAsync(snapshot, TestContext.Current.CancellationToken)).RunId);
        var published = (await store.GetAsync(draft.Slug!, TestContext.Current.CancellationToken))!;
        Assert.Equal("Ручное название", published.Content.Name);
        Assert.Equal("CO", published.Countries.Single().Code);
        Assert.Single(published.Photos);
        Assert.Equal(31m, published.Variants.First(v => v.WeightGrams == 250).Price);
        Assert.Single(await store.RoasterTagsAsync(r.Id, TestContext.Current.CancellationToken));
        Assert.Single(await store.RoastersAsync(["decaf"], TestContext.Current.CancellationToken));
        // A cheap 1 kg bag cannot satisfy a 250 g price filter.
        Assert.Empty((await store.ListAsync(new() { WeightGrams = 250, Currency = "BYN", MaxPrice = 25 }, TestContext.Current.CancellationToken)).Items);
        var stale = Snapshot('c', snapshot.Snapshot.CollectedAtUtc.AddMinutes(-1));
        await Assert.ThrowsAsync<CoffeeCatalogException>(() => store.ImportAsync(stale, TestContext.Current.CancellationToken));
        Assert.Equal(31m, (await store.GetAsync(draft.Slug!, TestContext.Current.CancellationToken))!.Variants.First(v => v.WeightGrams == 250).Price);
        await Assert.ThrowsAsync<CoffeeCatalogException>(() => store.EditAsync(draft.Id,
            new(draft.Content, ["CO"], [], "Published", draft.Version), TestContext.Current.CancellationToken));
        await store.EditTagAsync(tag.Id, new(tag.Name, null, 0, false), TestContext.Current.CancellationToken);
        Assert.Empty(await store.RoasterTagsAsync(r.Id, TestContext.Current.CancellationToken));
        Assert.Single(await store.AdminRoasterTagsAsync(r.Id, TestContext.Current.CancellationToken));
        Assert.True(await store.ArchiveAsync(draft.Id, TestContext.Current.CancellationToken));
        Assert.Null(await store.GetAsync(draft.Slug!, TestContext.Current.CancellationToken));
        Assert.Contains(await store.CountriesAsync(TestContext.Current.CancellationToken), c => c.Code == "DO");
    }

    [Theory]
    [InlineData("unknown", "name", 1, null, true)]
    [InlineData("single_origin", "name", 1, null, true)]
    [InlineData("blend", "name", 1, null, false)]
    [InlineData("unknown", "name", 2, null, false)]
    [InlineData("unknown", null, 1, null, false)]
    [InlineData("blend", "properties.Страна", 2, null, true)]
    [InlineData("unknown", "", 1, null, false)]
    [InlineData("unknown", "name", 1, "ambiguous_congo_country", false)]
    public async Task Import_AcceptsOneNamedCountryAndRetainsAmbiguousOriginWarnings(string composition, string? evidence, int countries, string? reviewWarning, bool accepted)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await db.Database.EnsureCreatedAsync(ct);
        var roaster = new Roaster("Test"); db.Roasters.Add(roaster); await db.SaveChangesAsync(ct);
        var snapshot = Snapshot('a', DateTimeOffset.UtcNow.AddMinutes(-2));
        snapshot.Snapshot.Products[0].CompositionKind = composition;
        snapshot.Snapshot.Products[0].ReviewWarnings = reviewWarning is null ? [] : [reviewWarning];
        snapshot.Snapshot.Products[0].Origins = new[]
        {
            new CoffeeSnapshotOrigin { CountryCode = "CO", EvidenceField = evidence },
            new CoffeeSnapshotOrigin { CountryCode = "ET", EvidenceField = evidence }
        }.Take(countries).ToArray();
        await Store(db, roaster.Id).ImportAsync(snapshot, ct);
        var product = await db.CoffeeProducts.Include(p => p.Countries).SingleAsync(ct);
        Assert.Equal(accepted ? countries : 0, product.Countries.Count);
        Assert.Equal("regular", product.CaffeineCode);
        var source = await db.CoffeeProductSources.SingleAsync(ct);
        Assert.Equal(!accepted, source.ReviewWarnings.Any(w => w.StartsWith("country_requires_confirmation:", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Import_RejectsIncompleteDuplicateOrInvalidMoney_BeforeChangingTheCatalogue()
    {
        await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken); var r = new Roaster("Test"); db.Roasters.Add(r); await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var store = Store(db, r.Id);
        var request = Snapshot('a', DateTimeOffset.UtcNow.AddMinutes(-2));
        request.Snapshot.Complete = false;
        await Assert.ThrowsAsync<CoffeeCatalogException>(() => store.ImportAsync(request, TestContext.Current.CancellationToken));
        request.Snapshot.Complete = true; request.Snapshot.Products[0].Variants[0].Price = -1;
        await Assert.ThrowsAsync<CoffeeCatalogException>(() => store.ImportAsync(request, TestContext.Current.CancellationToken));
        request.Snapshot.Products[0].Variants[0].Price = 30;
        request.Snapshot.Products[0].Variants[1].ExternalVariantId = "v1";
        await Assert.ThrowsAsync<CoffeeCatalogException>(() => store.ImportAsync(request, TestContext.Current.CancellationToken));
        Assert.Empty(await db.CoffeeProducts.ToArrayAsync(TestContext.Current.CancellationToken));
        var price = JsonSerializer.Deserialize<CoffeeSnapshotVariant>("{\"price\":\"30.00\"}", new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(30m, price!.Price);
    }

    [Fact]
    public async Task AllUnavailableSnapshot_UpdatesStock_WhileUnexplainedEmptySnapshotIsRejected()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await db.Database.EnsureCreatedAsync(ct);
        var roaster = new Roaster("ROAST"); db.Roasters.Add(roaster); await db.SaveChangesAsync(ct);
        var store = Store(db, roaster.Id);
        await store.ImportAsync(Snapshot('a', DateTimeOffset.UtcNow.AddMinutes(-2)), ct);
        var product = await db.CoffeeProducts.SingleAsync(ct);
        product.SetStatus(CoffeePublicationStatus.Published); await db.SaveChangesAsync(ct);
        var versionBeforeAvailabilityOnlyImport = product.Version;
        var next = Snapshot('b', DateTimeOffset.UtcNow.AddMinutes(-1));
        next.Snapshot.Products = [];
        await Assert.ThrowsAsync<CoffeeCatalogException>(() => store.ImportAsync(next, ct));
        Assert.All(await db.Set<CoffeeVariant>().ToArrayAsync(ct), v => Assert.Equal(CoffeeAvailability.InStock, v.Availability));
        next.Snapshot.Excluded = [new() { SourceProductId = "p1", Reason = "not_purchasable" }];
        var result = await store.ImportAsync(next, ct);
        Assert.Equal("Applied", result.Status); Assert.Equal(0, result.Products);
        Assert.Equal(result.RunId, (await store.ImportAsync(next, ct)).RunId);
        Assert.All(await db.Set<CoffeeVariant>().ToArrayAsync(ct), v =>
        {
            Assert.Equal(CoffeeAvailability.OutOfStock, v.Availability);
            Assert.Equal(next.Snapshot.CollectedAtUtc.UtcDateTime, v.CheckedAtUtc);
        });
        Assert.Equal(CoffeePublicationStatus.Published, product.Status);
        Assert.True(product.Version > versionBeforeAvailabilityOnlyImport);
        Assert.Empty((await store.ListAsync(new(), ct)).Items);
    }

    [Fact]
    public async Task ProductBothOfferedAndNotPurchasable_IsRejectedWithoutChangingTheCatalogue()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await db.Database.EnsureCreatedAsync(ct);
        var roaster = new Roaster("ROAST"); db.Roasters.Add(roaster); await db.SaveChangesAsync(ct);
        var store = Store(db, roaster.Id);
        await store.ImportAsync(Snapshot('a', DateTimeOffset.UtcNow.AddMinutes(-2)), ct);
        async Task<object[]> State()
        {
            db.ChangeTracker.Clear();
            var version = (await db.CoffeeProducts.SingleAsync(ct)).Version;
            return [version, .. (await db.Set<CoffeeVariant>().OrderBy(v => v.ExternalVariantId).ToArrayAsync(ct))
                .Select(v => (object)(v.ExternalVariantId, v.Price, v.Availability, v.CheckedAtUtc))];
        }
        var before = await State();
        var next = Snapshot('b', DateTimeOffset.UtcNow.AddMinutes(-1));
        next.Snapshot.Products[0].Variants[0].Price = 99;
        next.Snapshot.Excluded = [new() { SourceProductId = "p1", Reason = "not_purchasable" }];
        await Assert.ThrowsAsync<CoffeeCatalogException>(() => store.ImportAsync(next, ct));
        Assert.Equal(before, await State());

        // An unrelated unavailable product, or another exclusion reason, is not a contradiction.
        next.Snapshot.Excluded = [new() { SourceProductId = "p2", Reason = "not_purchasable" }, new() { SourceProductId = "p1", Reason = "not_whole_beans" }];
        Assert.Equal("Applied", (await store.ImportAsync(next, ct)).Status);
        Assert.Contains(await db.Set<CoffeeVariant>().ToArrayAsync(ct), v => v.Price == 99);
    }

    [Fact]
    public async Task ReportedPreApplyFailureCanResumeWithSameSnapshotIdentity()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await db.Database.EnsureCreatedAsync(ct);
        var roaster = new Roaster("ROAST");
        db.Roasters.Add(roaster);
        await db.SaveChangesAsync(ct);
        var store = Store(db, roaster.Id);
        var request = Snapshot('d', DateTimeOffset.UtcNow.AddMinutes(-2));

        await store.RecordFailureAsync(new CoffeeImportFailureDto(request.SourceKey, request.SnapshotId,
            request.Snapshot.CollectedAtUtc, "photos", "Media temporarily unavailable"), ct);
        var failed = await db.CoffeeImportRuns.SingleAsync(ct);
        Assert.Equal("Failed", failed.Status);

        var applied = await store.ImportAsync(request, ct);

        Assert.Equal("Applied", applied.Status);
        Assert.Single(await db.CoffeeProducts.ToArrayAsync(ct));
        Assert.Equal(applied.RunId, (await store.ImportAsync(request, ct)).RunId);
        Assert.Equal("Applied", (await db.CoffeeImportRuns.SingleAsync(ct)).Status);
        Assert.NotEqual(request.SnapshotId, (await db.CoffeeImportRuns.SingleAsync(ct)).PayloadHash);
        request.Snapshot.Products[0].Name = "Different content with same identity";
        await Assert.ThrowsAsync<CoffeeCatalogException>(() => store.ImportAsync(request, ct));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingOffersAreRetiredOnlyWhenCoverageIsConfirmed(bool completeCoverage)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await db.Database.EnsureCreatedAsync(ct);
        var roaster = new Roaster("ROAST");
        db.Roasters.Add(roaster);
        await db.SaveChangesAsync(ct);
        var store = Store(db, roaster.Id);
        var first = Snapshot('e', DateTimeOffset.UtcNow.AddMinutes(-2));
        var missing = JsonSerializer.Deserialize<CoffeeSnapshotProduct>(
            JsonSerializer.Serialize(first.Snapshot.Products[0]))!;
        missing.SourceProductId = "p2";
        missing.Variants[0].ExternalVariantId = "p2-v1";
        missing.Variants[1].ExternalVariantId = "p2-v2";
        first.Snapshot.Products = [first.Snapshot.Products[0], missing];
        first.Snapshot.Coverage[0].ExpectedProducts = 2;
        first.Snapshot.Coverage[0].DiscoveredProducts = 2;
        await store.ImportAsync(first, ct);

        var next = Snapshot('f', first.Snapshot.CollectedAtUtc.AddMinutes(1));
        next.Snapshot.Coverage[0].ExpectedProducts = completeCoverage ? 1 : 2;
        next.Snapshot.Coverage[0].DiscoveredProducts = 1;
        var result = await store.ImportAsync(next, ct);

        db.ChangeTracker.Clear();
        var source = await db.CoffeeProductSources.Include(s => s.Variants)
            .SingleAsync(s => s.ExternalProductId == "p2", ct);
        Assert.Equal(completeCoverage, result.MissingAvailabilityApplied);
        Assert.Equal(!completeCoverage, source.IsPresent);
        Assert.All(source.Variants, variant => Assert.Equal(
            completeCoverage ? CoffeeAvailability.Unknown : CoffeeAvailability.InStock,
            variant.Availability));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PartialOrUnverifiedPaginationPreservesMissingCoffee(bool verifiedPages, bool parseError)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await db.Database.EnsureCreatedAsync(ct);
        var roaster = new Roaster("ROAST"); db.Roasters.Add(roaster); await db.SaveChangesAsync(ct);
        var store = Store(db, roaster.Id);
        var first = Snapshot('a', DateTimeOffset.UtcNow.AddDays(-10));
        var missing = JsonSerializer.Deserialize<CoffeeSnapshotProduct>(JsonSerializer.Serialize(first.Snapshot.Products[0]))!;
        missing.SourceProductId = "p2";
        missing.Variants[0].ExternalVariantId = "p2-v1";
        missing.Variants[1].ExternalVariantId = "p2-v2";
        first.Snapshot.Products = [first.Snapshot.Products[0], missing];
        first.Snapshot.Coverage[0] = new() { DiscoveredProducts = 2 };
        await store.ImportAsync(first, ct);

        var next = Snapshot('b', DateTimeOffset.UtcNow.AddDays(-1));
        next.Snapshot.Coverage[0] = new() { DiscoveredProducts = 1, PaginationVerified = verifiedPages };
        if (parseError) next.Snapshot.Excluded = [new() { SourceProductId = "p2", Reason = "parse_error" }];
        next.Snapshot.Products[0].Variants[0].Price = 25;
        await store.ImportAsync(next, ct);
        db.ChangeTracker.Clear();
        var source = await db.CoffeeProductSources.Include(s => s.Variants).SingleAsync(s => s.ExternalProductId == "p2", ct);
        Assert.All(source.Variants, v => Assert.Equal(CoffeeAvailability.InStock, v.Availability));
        var final = Snapshot('c', DateTimeOffset.UtcNow.AddMinutes(-1));
        final.Snapshot.Coverage = next.Snapshot.Coverage;
        final.Snapshot.Excluded = next.Snapshot.Excluded;
        await store.ImportAsync(final, ct);
        db.ChangeTracker.Clear();
        source = await db.CoffeeProductSources.Include(s => s.Variants).SingleAsync(s => s.ExternalProductId == "p2", ct);
        Assert.All(source.Variants, v => Assert.Equal(verifiedPages && !parseError ? CoffeeAvailability.Unknown : CoffeeAvailability.InStock, v.Availability));
    }

    [Fact]
    public async Task PartialCountedSnapshotDoesNotRetireMissingCoffee()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await db.Database.EnsureCreatedAsync(ct);
        var roaster = new Roaster("ROAST"); db.Roasters.Add(roaster); await db.SaveChangesAsync(ct);
        var store = Store(db, roaster.Id);
        var first = Snapshot('a', DateTimeOffset.UtcNow.AddMinutes(-2));
        var missing = JsonSerializer.Deserialize<CoffeeSnapshotProduct>(JsonSerializer.Serialize(first.Snapshot.Products[0]))!;
        missing.SourceProductId = "p2";
        missing.Variants[0].ExternalVariantId = "p2-v1";
        missing.Variants[1].ExternalVariantId = "p2-v2";
        first.Snapshot.Products = [first.Snapshot.Products[0], missing];
        first.Snapshot.Coverage[0] = new() { ExpectedProducts = 2, DiscoveredProducts = 2 };
        await store.ImportAsync(first, ct);
        var next = Snapshot('b', DateTimeOffset.UtcNow.AddMinutes(-1));
        next.Snapshot.Coverage[0] = new() { ExpectedProducts = 2, DiscoveredProducts = 2 };
        next.Snapshot.Excluded = [new() { SourceProductId = "p2", Reason = "parse_error" }];
        next.Snapshot.Products[0].Variants[0].Price = 25;
        var result = await store.ImportAsync(next, ct);
        Assert.False(result.MissingAvailabilityApplied);
        db.ChangeTracker.Clear();
        var sources = await db.CoffeeProductSources.Include(s => s.Variants).ToArrayAsync(ct);
        Assert.All(sources.Single(s => s.ExternalProductId == "p2").Variants, v => Assert.Equal(CoffeeAvailability.InStock, v.Availability));
        Assert.Equal(25m, sources.Single(s => s.ExternalProductId == "p1").Variants.Single(v => v.ExternalVariantId == "v1").Price);
    }

    private static CoffeeCatalogStore Store(ShopsDbContext db, Guid roasterId) => new(db,
        Options.Create(new MediaPublicUrlOptions { PublicEndpoint = "https://media.example", ImageProxyEndpoint = "https://images.example" }),
        Options.Create(new CoffeeImportOptions { Roasters = new() { ["roast.by"] = new() { ["ROAST"] = roasterId } } }),
        Mock.Of<IPublicAddressService>(), NullLogger<CoffeeCatalogStore>.Instance);
    internal static CoffeeSnapshotImportRequest Snapshot(char id, DateTimeOffset date) => new()
    {
        SourceKey = "roast.by", SnapshotId = new string(id, 64), Snapshot = new()
        {
            SchemaVersion = 1, Source = "https://roast.by/", Complete = true, CollectedAtUtc = date,
            Coverage = [new() { ExpectedProducts = 1, DiscoveredProducts = 1 }],
            Products = [new()
            {
                SourceKey = "roast.by", SourceProductId = "p1", SourceUrl = "https://roast.by/coffee/p1/",
                RoasterName = "ROAST", Name = "Колумбия", ProductKind = "roasted_beans", ProductForm = "whole_beans",
                Origins = [new() { CountryCode = "CO", EvidenceField = "properties.Страна" }],
                ImageUrls = ["https://roast.by/photo.jpg"],
                StoredPhotos = [new(Guid.NewGuid(), "coffees/" + new string('a', 64) + ".jpg", "coffee.jpg", "image/jpeg", 100, "https://roast.by/photo.jpg")],
                Variants = [new() { ExternalVariantId = "v1", WeightGrams = 250, Price = 30, Currency = "BYN", AvailableForPurchase = true },
                    new() { ExternalVariantId = "v2", WeightGrams = 1000, Price = 20, Currency = "BYN", AvailableForPurchase = true }]
            }]
        }
    };
}
