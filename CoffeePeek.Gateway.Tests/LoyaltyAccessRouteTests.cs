using System.Text.Json;
namespace CoffeePeek.Gateway.Tests;
public sealed class LoyaltyAccessRouteTests
{
    [Fact]
    public void LoyaltyRouteUsesExistingGatewayAuthenticationAndShopsCluster()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../"));
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "CoffeePeek.Gateway/appsettings.json")));
        var route = document.RootElement.GetProperty("ReverseProxy").GetProperty("Routes").GetProperty("shops-loyalty-route");
        Assert.Equal("Authenticated", route.GetProperty("AuthorizationPolicy").GetString());
        Assert.Equal("shops-cluster", route.GetProperty("ClusterId").GetString());
        Assert.Equal("/api/loyalty/{**remainder}", route.GetProperty("Match").GetProperty("Path").GetString());
    }
}
