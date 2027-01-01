using System.Net;
using CoffeePeek.Account.Infrastructure.Consumers;
using CoffeePeek.AccountService.Controllers;
using CoffeePeek.Contract.Events.Leaderboards;
using CoffeePeek.Shared.Kernel.Leaderboards;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CoffeePeek.Account.Infrastructure.Tests;

public sealed class RetiredLeaderboardTests
{
    [Fact]
    public async Task LegacyLeaderboardEndpointIsNoLongerExposed()
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().AddApplicationPart(typeof(AdminUsersController).Assembly);
        builder.Services.AddAuthorization();
        await using var application = builder.Build();
        application.MapControllers();
        await application.StartAsync(ct);
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(application.Urls.Single()) };
            using var response = await client.GetAsync("/api/v1/leaderboard?period=week", ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        finally
        {
            await application.StopAsync(ct);
        }

        var config = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "gateway-smoke.json")).Build();
        Assert.DoesNotContain(config.GetSection("ReverseProxy:Routes").GetChildren(),
            route => route["Match:Path"]?.StartsWith("/api/v1/leaderboard", StringComparison.OrdinalIgnoreCase) == true);
    }

    [Fact]
    public async Task PreviouslyQueuedScoreMessagesDrainWithoutAStoreOrAwardingPoints()
    {
        // Deployment can leave old messages in the durable outbox. Their wire type remains readable,
        // but the new consumer needs no database, leaderboard store or score calculation.
        var message = new ActivityScoreChanged(LeaderboardActivityKind.CheckIn,
            Guid.NewGuid(), Guid.NewGuid(), 123, true, DateTime.UtcNow);
        await new ActivityScoreChangedHandler().Handle(message, TestContext.Current.CancellationToken);
        await new ActivityScoreChangedHandler().Handle(message, TestContext.Current.CancellationToken);
    }
}
