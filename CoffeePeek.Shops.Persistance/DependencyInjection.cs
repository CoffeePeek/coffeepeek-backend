using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Extentions;
using CoffeePeek.Shared.Persistence;
using CoffeePeek.Shared.Persistence.Data;
using CoffeePeek.Shared.Persistence.Extensions;
using CoffeePeek.Shops.Application.Features.CheckIn;
using CoffeePeek.Shops.Application.Features.CoffeeShop.GetCoffeeShop;
using CoffeePeek.Shops.Application.Features.CoffeeZones;
using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeZoneAggregate;
using CoffeePeek.Shops.Domain.Aggregates.ShopTagAggregate;
using CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Modules;
using CoffeePeek.Shops.Persistance.Queries;
using CoffeePeek.Shops.Persistance.Repositories;
using CoffeePeek.Shops.Application.PublicAddresses;
using CoffeePeek.Shops.Persistance.PublicAddresses;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CoffeePeek.Shops.Persistance;

public static class DependencyInjection
{
    public static IServiceCollection AddPersistence(this IServiceCollection services, WebApplicationBuilder builder)
    {
        services.Configure<PublicAddressOptions>(builder.Configuration.GetSection("PublicAddresses"));
        services.Configure<CoffeePeek.Shops.Application.Features.CoffeeCatalog.CoffeeImportOptions>(builder.Configuration.GetSection("CoffeeImportOptions"));
        services.AddOptions<CoffeePeek.Shops.Application.Features.CoffeeCatalog.RoasterCoffeeShelfOptions>()
            .Bind(builder.Configuration.GetSection("RoasterCoffeeShelfOptions"))
            .Validate(o => o.DefaultCurrency is "BYN" or "RUB" &&
                o.PreferredCurrencies.All(p => p.Key != Guid.Empty && p.Value is "BYN" or "RUB"),
                "Shelf currencies must be BYN or RUB and roaster IDs must be nonempty.")
            .ValidateOnStart();
        services.AddScoped<IPublicAddressService, PublicAddressService>();
        services.AddSingleton<IPublicAddressOwnerWriter, PublicAddressOwnerWriter>();
        if (builder.Environment.IsDevelopment())
        {
            builder.AddNpgsqlDbContext<ShopsDbContext>(
                connectionName: AppResources.ShopsDb,
                configureDbContextOptions: ConfigureShopsDatabase,
                configureSettings: settings => { settings.DisableRetry = true; }
            );
        }
        else
        {
            var connectionString = services.AddValidateOptions<PostgresCpOptions>().ConnectionString;

            services.AddDatabase<ShopsDbContext>(
                connectionString,
                ConfigureShopsDatabase
            );
        }

        services.AddScoped<IUnitOfWork, UnitOfWork<ShopsDbContext>>();


        services.AddShopsModule();
        services.AddLoyaltyModule();
        services.AddMenuModule();
        services.AddCommunityModule();
        services.AddScoped<CoffeePeek.Shops.Application.Features.Admin.Stats.IAdminUserActivitySourceReader,
            CoffeePeek.Shops.Persistance.Queries.AdminUserActivitySourceReader>();
        services.AddCoffeeCatalogModule();
        services.AddDiscoveryModule();
        services.AddShelfModule();
        services.AddAppDistributionModule();
        services.AddAttributionModule();
        services.AddCacheModule();

        return services;
    }

    internal static void ConfigureShopsDatabase(DbContextOptionsBuilder options) =>
        options.AddInterceptors(new CheckInAuditInterceptor(), new ShopTransactionFailureLogger())
            .ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.TransactionError));
}
