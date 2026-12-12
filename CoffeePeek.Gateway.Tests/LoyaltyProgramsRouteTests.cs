using System.Text.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;
namespace CoffeePeek.Gateway.Tests;
public sealed class LoyaltyProgramsRouteTests
{
    [Fact]
    public void OnlyExactPublicProgramReadsAreAnonymousAndMoreSpecificThanPrivateCatchAll()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../"));
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "CoffeePeek.Gateway/appsettings.json")));
        var routes = doc.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");
        var privateRoute = routes.GetProperty("shops-loyalty-route");
        Assert.Equal("Authenticated", privateRoute.GetProperty("AuthorizationPolicy").GetString());
        foreach (var name in new[] { "shops-loyalty-public-program-route", "shops-loyalty-public-shop-route" })
        {
            var route = routes.GetProperty(name);
            Assert.Equal("Anonymous", route.GetProperty("AuthorizationPolicy").GetString());
            Assert.Equal("shops-cluster", route.GetProperty("ClusterId").GetString());
            Assert.Equal(new[] { "GET" }, route.GetProperty("Match").GetProperty("Methods").EnumerateArray().Select(x => x.GetString()));
            Assert.True(Rank(route) < Rank(privateRoute));
        }
    }
    private static decimal Rank(JsonElement route) => RoutePrecedence.ComputeInbound(TemplateParser.Parse(route.GetProperty("Match").GetProperty("Path").GetString()!));
}
