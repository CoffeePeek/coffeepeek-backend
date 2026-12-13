using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shops.Application.Features.Review.Reports;
using CoffeePeek.Shops.Domain.Aggregates.ReviewAggregate;
using CoffeePeek.ShopsService.Controllers;
using FluentAssertions;
using Moq;
using Wolverine;

namespace CoffeePeek.ShopsService.Tests;

public class OpenApiDocumentGenerationTests
{
    [Fact]
    public async Task OpenApiDocument_GeneratesCanonicalCheckInsAndPreservesReportStatusBinding()
    {
        var ct = TestContext.Current.CancellationToken;
        var bus = DispatchProxy.Create<IMessageBus, ReviewReportApiContractTests.RecordingBus>();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        { ApplicationName = typeof(AdminReviewReportsController).Assembly.GetName().Name, EnvironmentName = "Testing" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        { ["GatewayAuth:SecretKey"] = "openapi-test-gateway-secret-at-least-32-characters" });
        builder.Services.AddPresentation(builder.Configuration);
        builder.Services.AddSingleton(bus);
        builder.Services.AddSingleton(Mock.Of<IUserContext>());
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        await using var app = builder.Build();
        app.UseDeveloperExceptionPage();
        app.Use((context, next) =>
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Admin")], "test"));
            return next(context);
        });
        app.UseAuthorization();
        app.MapControllers();
        app.MapOpenApi();
        await app.StartAsync(ct);
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            foreach (var (query, expected) in new[]
                     {
                         ("", ReviewReportStatus.Pending),
                         ("?status=Pending", ReviewReportStatus.Pending),
                         ("?status=Dismissed", ReviewReportStatus.Dismissed),
                         ("?status=CheckInDeleted", ReviewReportStatus.CheckInDeleted)
                     })
            {
                using var response = await client.GetAsync($"/api/admin/check-in-reports{query}", ct);
                response.StatusCode.Should().Be(HttpStatusCode.OK);
                ((ReviewReportApiContractTests.RecordingBus)(object)bus).LastMessage
                    .Should().Be(new GetReviewReportsQuery(expected, 1, 20));
            }

            using var documentResponse = await client.GetAsync("/openapi/v1.json", ct);
            var body = await documentResponse.Content.ReadAsStringAsync(ct);
            documentResponse.StatusCode.Should().Be(HttpStatusCode.OK,
                "the real Shops OpenAPI document must generate successfully; body: {0}", body);
            using var document = JsonDocument.Parse(body);
            document.RootElement.GetProperty("openapi").GetString().Should().StartWith("3.2.");
            var paths = document.RootElement.GetProperty("paths");
            AssertSavedCollectionContract(document.RootElement, paths);
            AssertLoyaltyDraftContract(document.RootElement, paths);
            var timeline = paths.GetProperty("/api/v1/feed").GetProperty("get");
            timeline.GetProperty("parameters").EnumerateArray().Select(x => x.GetProperty("name").GetString())
                .Should().Contain(new[] { "citySlug", "coffeeShopSlug", "authorSlug", "pageSize", "cursor" });
            var timelineEnvelope = ResolveSchema(document.RootElement,
                timeline.GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema"));
            var timelinePage = SchemaProperties(document.RootElement, SchemaProperties(document.RootElement, timelineEnvelope)["data"]);
            timelinePage.Keys.Should().Contain(new[] { "items", "nextCursor" });
            var timelineItems = ResolveSchema(document.RootElement, timelinePage["items"]);
            SchemaProperties(document.RootElement, timelineItems.GetProperty("items")).Keys
                .Should().Contain(new[] { "publishedAtUtc", "checkIn" });
            var reports = paths.GetProperty("/api/admin/check-in-reports").GetProperty("get");
            reports.GetProperty("security").EnumerateArray()
                .SelectMany(requirement => requirement.EnumerateObject()).Select(scheme => scheme.Name)
                .Should().Contain("Bearer");
            foreach (var route in new[] { "/api/Catalogs/roasters", "/api/v1/roasters/search", "/api/v1/roasters/facets", "/api/v1/discovery/search" })
                paths.TryGetProperty(route, out _).Should().BeFalse();
            var picker = paths.GetProperty("/api/CoffeeShops").GetProperty("get");
            picker.GetProperty("deprecated").GetBoolean().Should().BeTrue();
            picker.GetProperty("parameters").EnumerateArray().Select(p => p.GetProperty("name").GetString())
                .Should().BeEquivalentTo(new[] { "city", "q", "page", "pageSize" });
            foreach (var route in new[] { "/api/CoffeeShops/{slug}", "/api/CoffeeShops/by-slug/{slug}", "/api/v1/coffee-shops/search" })
            {
                var operation = paths.GetProperty(route).GetProperty(route.EndsWith("/search") ? "post" : "get");
                (operation.TryGetProperty("deprecated", out var deprecated) && deprecated.GetBoolean()).Should().BeFalse();
            }
            var parameters = paths.GetProperty("/api/roasters").GetProperty("get").GetProperty("parameters");
            parameters.EnumerateArray().Select(p => p.GetProperty("name").GetString()).Should().Equal("tags");
            body.Should().NotContain("coffeeCatalogUpdatedAtUtc");

            var checkIns = paths.GetProperty("/api/v1/check-ins");
            checkIns.TryGetProperty("post", out var create).Should().BeTrue();
            checkIns.TryGetProperty("get", out var feed).Should().BeTrue();
            paths.GetProperty("/api/v1/check-ins/mine").TryGetProperty("get", out _).Should().BeTrue();
            paths.GetProperty("/api/v1/check-ins/{id}").TryGetProperty("get", out _).Should().BeTrue();
            var request = ResolveSchema(document.RootElement,
                create.GetProperty("requestBody").GetProperty("content").GetProperty("application/json").GetProperty("schema"));
            request.GetProperty("required").EnumerateArray().Select(x => x.GetString())
                .Should().BeEquivalentTo(new[] { "coffeeShopSlug", "visitedAt" });
            var requestProperties = request.GetProperty("properties");
            requestProperties.TryGetProperty("drinkSlug", out _).Should().BeTrue();
            requestProperties.TryGetProperty("customDrinkName", out _).Should().BeTrue();
            foreach (var identity in new[] { "coffeeShopId", "userId", "username", "drinkDefinitionId" })
                requestProperties.TryGetProperty(identity, out _).Should().BeFalse();

            var envelope = ResolveSchema(document.RootElement,
                create.GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema"));
            var publicDto = SchemaProperties(document.RootElement, envelope)["data"];
            var dtoProperties = SchemaProperties(document.RootElement, publicDto);
            foreach (var field in new[] { "id", "shop", "author", "drinkSlug", "customDrinkName" })
                dtoProperties.TryGetValue(field, out _).Should().BeTrue();
            foreach (var identity in new[] { "shopId", "userId", "drinkDefinitionId", "drink" })
                dtoProperties.TryGetValue(identity, out _).Should().BeFalse();
            dtoProperties.Keys.Should().Contain(new[] { "drinkPhotoUrl", "drinkPhotoVariants" });
            var photoSchema = ResolveSchema(document.RootElement, dtoProperties["photos"]).GetProperty("items");
            SchemaProperties(document.RootElement, photoSchema).Keys.Should().Contain(new[] { "url", "variants" });
            var variantRoute = paths.GetProperty("/api/v1/check-ins/{id}/photos/{photoId}/variants/{source}/{recipe}/{purpose}.{format}");
            foreach (var method in new[] { "get", "head" })
                variantRoute.GetProperty(method).GetProperty("responses").EnumerateObject().Select(p => p.Name)
                    .Should().Contain(new[] { "200", "304", "404", "503" });
            var filters = feed.GetProperty("parameters").EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToArray();
            filters.Should().Contain(new[] { "citySlug", "coffeeShopSlug", "authorSlug" });
            filters.Should().NotContain(new[] { "cityId", "coffeeShopId", "userId" });
            foreach (var path in paths.EnumerateObject().Select(x => x.Name))
            {
                path.Should().NotContain("CoffeeShopReviews").And.NotContain("/api/CheckIns")
                    .And.NotContain("/api/v2/check-ins").And.NotContain("/api/admin/review-reports");
            }
        }
        finally
        {
            await app.StopAsync(ct);
        }
    }

    private static void AssertLoyaltyDraftContract(JsonElement document, JsonElement paths)
    {
        Dictionary<string, JsonElement> Request(string path, string method) => SchemaProperties(document,
            paths.GetProperty(path).GetProperty(method).GetProperty("requestBody").GetProperty("content")
                .GetProperty("application/json").GetProperty("schema"));

        var create = Request("/api/loyalty/owner/businesses/{id}/programs/drafts", "post");
        create.Keys.Should().BeEquivalentTo("requestId", "rules");
        var save = Request("/api/loyalty/owner/programs/{id}/draft", "put");
        save.Keys.Should().BeEquivalentTo("requestId", "rules", "businessId", "expectedRevision");
        ResolveSchema(document, save["businessId"]).GetProperty("format").GetString().Should().Be("uuid");
    }

    private static void AssertSavedCollectionContract(JsonElement document, JsonElement paths)
    {
        const string route = "/api/v1/saved-collections";
        var create = paths.GetProperty(route).GetProperty("post").GetProperty("responses");
        create.EnumerateObject().Select(response => response.Name)
            .Should().Contain(new[] { "201", "400", "401", "409", "503" }).And.NotContain("200");
        var created = create.GetProperty("201");
        created.GetProperty("headers").GetProperty("Location").GetProperty("schema")
            .GetProperty("type").GetString().Should().Be("string");
        var envelope = created.GetProperty("content").GetProperty("application/json").GetProperty("schema");
        SchemaProperties(document, SchemaProperties(document, envelope)["data"]).Keys
            .Should().Contain(new[] { "id", "items", "revision" });

        var delete = paths.GetProperty(route + "/{id}").GetProperty("delete").GetProperty("responses");
        delete.EnumerateObject().Select(response => response.Name)
            .Should().Contain(new[] { "204", "404" }).And.NotContain("200");
        var noContent = delete.GetProperty("204");
        if (noContent.TryGetProperty("content", out var content)) content.EnumerateObject().Should().BeEmpty();

        var replace = paths.GetProperty(route + "/{id}/items").GetProperty("put").GetProperty("responses");
        replace.EnumerateObject().Select(response => response.Name).Should().Contain(new[] { "200", "400", "404", "409" });

        var membership = paths.GetProperty(route + "/membership/{kind}/{slug}").GetProperty("put").GetProperty("responses");
        var headers = membership.GetProperty("200").GetProperty("headers");
        foreach (var header in new[] { "X-CoffeePeek-Is-Favorite", "X-CoffeePeek-Membership-Changed" })
            headers.GetProperty(header).GetProperty("schema").GetProperty("type").GetString().Should().Be("boolean");

        foreach (var collectionRoute in new[] { route, "/api/v1/favorite-collections" })
        {
            var cover = paths.GetProperty(collectionRoute + "/{id}/cover/{photoId}").GetProperty("get").GetProperty("responses");
            cover.EnumerateObject().Select(response => response.Name).Should().Contain(new[] { "200", "404", "503" });
            cover.GetProperty("200").GetProperty("content").EnumerateObject().Select(media => media.Name)
                .Should().BeEquivalentTo(new[] { "image/jpeg", "image/png", "image/webp" });
        }
    }

    private static Dictionary<string, JsonElement> SchemaProperties(JsonElement document, JsonElement schema)
    {
        schema = ResolveSchema(document, schema);
        var properties = new Dictionary<string, JsonElement>();
        if (schema.TryGetProperty("properties", out var direct))
            foreach (var property in direct.EnumerateObject()) properties[property.Name] = property.Value;
        foreach (var composition in new[] { "allOf", "anyOf", "oneOf" })
            if (schema.TryGetProperty(composition, out var parts))
                foreach (var part in parts.EnumerateArray())
                    foreach (var property in SchemaProperties(document, part)) properties[property.Key] = property.Value;
        return properties;
    }

    private static JsonElement ResolveSchema(JsonElement document, JsonElement schema)
    {
        if (!schema.TryGetProperty("$ref", out var reference)) return schema;
        var current = document;
        foreach (var segment in reference.GetString()![2..].Split('/'))
            current = current.GetProperty(segment.Replace("~1", "/").Replace("~0", "~"));
        return ResolveSchema(document, current);
    }
}
