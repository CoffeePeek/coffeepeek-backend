using System.Text.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;

namespace CoffeePeek.Gateway.Tests;

public sealed class LoyaltyOrderRouteTests
{
    [Theory]
    [InlineData("confirm")]
    [InlineData("cancel")]
    [InlineData("quotes")]
    public void OrderWritesAreForwardedOnlyByTheAuthenticatedShopsRoute(string action)
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../"));
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "CoffeePeek.Gateway/appsettings.json")));
        var request = action == "quotes" ? "/api/loyalty/work/orders/quotes" : $"/api/loyalty/work/orders/{Guid.NewGuid()}/{action}";
        var routes = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes");
        var matches = routes.EnumerateObject().Where(route =>
        {
            var match = route.Value.GetProperty("Match");
            if (match.TryGetProperty("Methods", out var methods) && !methods.EnumerateArray().Any(m => m.GetString() == "POST"))
                return false;
            var template = TemplateParser.Parse(match.GetProperty("Path").GetString()!);
            return new TemplateMatcher(template, new RouteValueDictionary()).TryMatch(request, new RouteValueDictionary());
        });
        var route = Assert.Single(matches);
        Assert.Equal("shops-loyalty-route", route.Name);
        Assert.Equal("Authenticated", route.Value.GetProperty("AuthorizationPolicy").GetString());
        Assert.Equal("shops-cluster", route.Value.GetProperty("ClusterId").GetString());
    }
}
