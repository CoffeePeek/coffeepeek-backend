using System.Text.Json;
using CoffeePeek.Contract.Dtos.Attribution;
using CoffeePeek.Shops.Application.Features.Attribution;
namespace CoffeePeek.Shops.Infrastructure.Tests.Attribution;

public sealed class AttributionRulesTests
{
    [Theory]
    [InlineData("instagram\n")]
    [InlineData("instagram.com")]
    [InlineData("SomeUser@example.com")]
    public void SourceCodeRejectsUncontrolledInput(string value) => Assert.Throws<AttributionException>(() => AttributionRules.Code(value));

    [Theory]
    [InlineData("https://instagram.com.evil.test")]
    [InlineData("https://notinstagram.com")]
    [InlineData("https://google.com:8443")]
    public void ReferrerClassificationUsesExactHosts(string origin)
    {
        var entry = new AttributionEntryDto("external", LandingPath: "/", ReferrerOrigin: origin);
        AttributionRules.Entry(entry);
        // A non-default port does not establish a trusted search/social origin.
        Assert.Equal("unknown", AttributionRules.External(entry).Source);
    }

    [Theory]
    [InlineData("{\"kind\":\"home\",\"id\":null}")]
    [InlineData("{\"kind\":\"home\",\"url\":\"https://evil.test\"}")]
    [InlineData("{\"kind\":\"entity\",\"entityType\":\"coffee_shop\",\"slug\":\"hello\",\"kind\":\"home\"}")]
    public void DestinationUnionRejectsIrrelevantOrDuplicateFields(string json)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new AttributionUnionConverterFactory());
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AttributionDestinationDto>(json, options));
    }

    [Fact]
    public void InstallationRequiresExplicitFirstRunFlag()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AttributionInstallationRequest>(
            "{\"contractVersion\":1,\"installationId\":\"11111111-1111-1111-1111-111111111111\",\"platform\":\"ios\",\"installChannel\":\"app_store\",\"context\":null}", new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    [Fact]
    public void ContextCannotImpersonateAnotherPostHogAccount()
    {
        var context = new AttributionClientContext("web", "1", "development", "browser_opt_in", "acquisition-v1", Guid.NewGuid().ToString());
        Assert.Throws<AttributionException>(() => AttributionRules.Context(context, Guid.NewGuid()));
    }
    [Fact]
    public void FailedRuleNamesTheFieldWithoutItsValue()
    {
        var destination = Assert.Throws<AttributionException>(() => AttributionRules.Destination(null));
        Assert.Equal("d is not null", destination.Rule);
        var request = new { Receipt = "", Campaign = "PRIVATE value" };
        var text = Assert.Throws<AttributionException>(() => AttributionRules.Text(request.Receipt, 4096));
        Assert.Equal("request.Receipt is 1-4096 characters", text.Rule);
        Assert.Equal("Invalid attribution request.", text.Message);
        var code = Assert.Throws<AttributionException>(() => AttributionRules.Code(request.Campaign));
        Assert.Equal("request.Campaign is a lowercase code", code.Rule);
    }
}
