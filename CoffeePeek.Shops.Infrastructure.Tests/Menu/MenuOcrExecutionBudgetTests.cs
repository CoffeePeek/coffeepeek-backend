using CoffeePeek.Contract.Events.Menu;
using CoffeePeek.Shops.Application.Abstractions;
using CoffeePeek.Shops.Application.Features.Menu.ParseMenuPhotos;
using CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;
using CoffeePeek.Shops.Infrastructure.Consumers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using Wolverine;
using Wolverine.Runtime.Handlers;
using Wolverine.RuntimeCompilation;

namespace CoffeePeek.Shops.Infrastructure.Tests.Menu;

public sealed class MenuOcrExecutionBudgetTests
{
    [Fact]
    public async Task DiscoveredMenuHandlers_OutliveProviderAndPhotoDownloads_WithoutChangingGlobalTimeout()
    {
        WolverineOptions? settings = null;
        using var host = Host.CreateDefaultBuilder()
            .ConfigureServices(services =>
            {
                services.AddOptions();
                services.AddSingleton(Mock.Of<IMenuVisionParser>());
                services.AddSingleton(Mock.Of<IMenuPhotoDownloader>());
                services.AddSingleton(Mock.Of<IQueryCoffeeDrinkRepository>());
            })
            .UseWolverine(options =>
            {
                settings = options;
                options.UseRuntimeCompilation();
                options.Discovery.DisableConventionalDiscovery();
                options.Discovery.IncludeType(typeof(ParseMenuPhotosHandler));
                options.Discovery.IncludeType<ParseMenuRequestedEventHandler>();
                options.Discovery.IncludeType<ParseMenuOcrJobRequestedEventHandler>();
            })
            .Build();

        await host.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            Assert.NotNull(settings);
            Assert.Equal(TimeSpan.FromSeconds(60), settings.DefaultExecutionTimeout);
            foreach (var message in new[] { typeof(ParseMenuPhotosCommand), typeof(ParseMenuRequestedEvent), typeof(ParseMenuOcrJobRequestedEvent) })
            {
                var graph = host.Services.GetRequiredService<HandlerGraph>();
                Assert.NotNull(graph.HandlerFor(message)); // Compile the lazy chain and apply its attributes.
                var chain = graph.ChainFor(message);
                Assert.NotNull(chain);
                // 180 seconds for the provider + four bounded 20-second photo downloads + commit headroom.
                Assert.InRange(chain.ExecutionTimeoutInSeconds ?? 0, 280, 300);
            }
        }
        finally
        {
            await host.StopAsync(TestContext.Current.CancellationToken);
        }
    }
}
