using CoffeePeek.Shops.Application;
using CoffeePeek.Shops.Infrastructure;
using CoffeePeek.Shops.Persistance;
using CoffeePeek.Shared.Persistence.Extensions;
using CoffeePeek.Shared.Web.Extensions;
using CoffeePeek.Shared.Web.Logging;
using CoffeePeek.Shops.Application.Features.CoffeeShop.GetCoffeeShop;
using CoffeePeek.Shops.Infrastructure.Consumers;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Application.Observability;
using CoffeePeek.ShopsService.Health;
using CoffePeek.ServiceDefaults;
using Serilog;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace CoffeePeek.ShopsService;

public static class InfrastructureExtensions
{
    public static WebApplicationBuilder AddApplication(this WebApplicationBuilder builder)
    {
        builder.AddServiceDataProtection("shops");
        builder.AddSerilogLogging("shops");
        builder.AddServiceDefaults();
        builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics => metrics.AddMeter(ShopsTelemetry.InstrumentationName, "Wolverine*"))
            .WithTracing(tracing => tracing.AddSource(ShopsTelemetry.InstrumentationName, "Wolverine"));
        builder.Services.AddHealthChecks()
            .AddCheck<ShopsDatabaseReadinessCheck>("shops_postgres", tags: ["ready"]);
        builder.WebHost
            .ConfigureWebhost();

        var applicationAssembly = typeof(GetCoffeeShopHandler).Assembly;
        var infrastructureAssembly = typeof(ModerationShopApproveHandler).Assembly;
        builder.AddWolverine(
            typeof(InfrastructureExtensions).Assembly,
            [applicationAssembly, infrastructureAssembly],
            [typeof(ShopsDbContext), typeof(CoffeePeek.Shops.Application.Features.Loyalty.ILoyaltyProgramWriter), typeof(CoffeePeek.Shops.Application.Features.Loyalty.ILoyaltyProgramReader), typeof(CoffeePeek.Shops.Application.Features.Loyalty.ILoyaltyPresentationStore), typeof(CoffeePeek.Shops.Application.Features.Loyalty.ILoyaltyVisitStore), typeof(CoffeePeek.Shops.Application.Features.Loyalty.ILoyaltyBaristaStore), typeof(CoffeePeek.Shops.Application.Features.Loyalty.ILoyaltyOrderStore), typeof(CoffeePeek.Shops.Application.Features.Loyalty.ILoyaltyAccessStore), typeof(CoffeePeek.Shops.Application.Features.Attribution.IAttributionPrivacyStore), typeof(CoffeePeek.Shops.Application.Features.Attribution.IAttributionStore), typeof(CoffeePeek.Shared.Kernel.Drinks.IDrinkCatalog), typeof(CoffeePeek.Shops.Domain.Aggregates.MenuAggregate.ICoffeeDrinkRepository), typeof(CoffeePeek.Shops.Application.Features.CoffeeCatalog.IPublicCoffeeCatalogReader), typeof(CoffeePeek.Shops.Application.Features.CoffeeCatalog.ICoffeeCatalogTagWriter),
                typeof(CoffeePeek.Shops.Application.Features.CoffeeCatalog.ICoffeeProductWriter),
                typeof(CoffeePeek.Shops.Application.Features.CoffeeCatalog.ICoffeeImportWriter),
                typeof(CoffeePeek.Shops.Application.Features.CoffeeCatalog.ICoffeeCutoutProjection),
                typeof(CoffeePeek.Shops.Application.Features.Discovery.IDiscoveryFavoritesStore),
                typeof(CoffeePeek.Shops.Application.Features.Discovery.IWantToTryStore),
                typeof(CoffeePeek.Shops.Application.Features.Discovery.IFavoriteCollectionsStore),
                typeof(CoffeePeek.Shops.Application.Features.Discovery.ISavedCollectionsStore),
                typeof(CoffeePeek.Shops.Application.Features.EditorialCollections.IEditorialCollectionsStore),
                typeof(CoffeePeek.Shops.Application.Features.Shelf.IShelfProfileStore),
                typeof(CoffeePeek.Shops.Application.Features.Discovery.IDiscoveryClassificationStore),
                typeof(CoffeePeek.Shops.Application.Features.Feed.ICheckInFeedReader),
                typeof(CoffeePeek.Shops.Application.PublicAddresses.IPublicCheckInProjector),
                typeof(CoffeePeek.Shops.Application.PublicAddresses.IPublicAddressService),
                typeof(CoffeePeek.Shops.Application.Abstractions.IProfileAddressLookup),
                typeof(CoffeePeek.Shared.Kernel.Geocoding.IAddressGeocoder),
                typeof(CoffeePeek.Shops.Application.Abstractions.IMenuVisionParser)]);

        builder.Services
            .AddApplication()
            .AddPersistence(builder)
            .AddInfrastructure(builder.Configuration)
            .AddPresentation(builder.Configuration);

        return builder;
    }

    public static void UseApplication(this WebApplication app)
    {
        app.UseCoffeePeekRequestLogging();

        app.UseExceptionHandler();
        app.UseResponseCaching();

        app.MapOpenApi();

        app.MapDefaultEndpoints();

        app.MapControllers();
    }
}
