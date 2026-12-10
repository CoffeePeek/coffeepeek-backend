using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Handlers;
using CoffeePeek.MediaService.Repositories;
using CoffeePeek.MediaService.Services;
using CoffeePeek.Shared.Auth.Extensions;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Extentions;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shared.Persistence;
using CoffeePeek.Shared.Persistence.Data;
using CoffeePeek.Shared.Persistence.Extensions;
using CoffeePeek.Shared.Web;
using CoffeePeek.Shared.Web.Handlers;
using CoffeePeek.Shared.Web.Extensions;
using CoffeePeek.Shared.Web.Logging;
using System.Text.Json.Serialization;
using CoffePeek.ServiceDefaults;
using CoffeePeek.MediaService.Services.Variants;
using CoffeePeek.MediaService.Services.Backfill;
using Wolverine.EntityFrameworkCore;
using CoffeePeek.MediaService.Services.CoffeeCutouts;
using Microsoft.Extensions.Options;

namespace CoffeePeek.MediaService;

public static class InfrastructureExtensions
{
    public static WebApplicationBuilder AddApplication(this WebApplicationBuilder builder)
    {
        // OpenTelemetry owns HTTP tracing; its filters/suppression protect signed storage/renderer URLs.
        builder.AddServiceDataProtection("media");
        builder.AddSerilogLogging("media");
        builder.ConfigureOpenTelemetry();
        var services = builder.Services;

        services.AddControllers()
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
            });
        services.AddProblemDetails();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<CheckInStorageState>();
        services.AddSingleton<CheckInStorageMonitor>();
        services.AddHostedService(sp => sp.GetRequiredService<CheckInStorageMonitor>());
        services.AddHealthChecks().AddCheck<CheckInStorageMonitor>("checkin-private-storage");
        builder.AddPostgresReadiness<MediaDbContext>();
        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.AddHeaderUserContext(builder.Configuration);

        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer<BearerSecurityTransformer>();
        });

        if (builder.Environment.IsDevelopment())
        {
            builder.AddNpgsqlDbContext<MediaDbContext>(
                connectionName: AppResources.MediaDb,
                configureDbContextOptions: opt => opt.AddInterceptors(new AuditInterceptor()),
                configureSettings: settings => { settings.DisableRetry = true; }
            );
        }
        else
        {
            var connectionString = services.AddValidateOptions<PostgresCpOptions>().ConnectionString;

            services.AddDatabase<MediaDbContext>(
                connectionString,
                opt => opt.AddInterceptors(new AuditInterceptor())
            );
        }

        services.AddScoped<IUnitOfWork, UnitOfWork<MediaDbContext>>();
        services.AddScoped<IPhotoRepository, PhotoRepository>();
        services.AddScoped<ClaimCheckInPhotosHandler>();
        services.AddScoped<ClaimShopPhotosHandler>();
        services.AddScoped<ClaimShelfBagPhotoHandler>();
        services.AddScoped<ClaimCollectionCoverHandler>();
        services.AddScoped<ClaimEditorialCollectionCoverHandler>();
        services.AddScoped<EditorialCoverObjects>();
        services.AddScoped<EditorialCoverCleanup>();
        services.AddHostedService<EditorialCoverCleanupWorker>();
        services.AddScoped<ConfirmAvatarUploadHandler>();
        services.AddScoped<CollectionCoverCleanup>();
        services.AddHostedService<CollectionCoverCleanupWorker>();
        services.AddScoped<CopyShelfBagCardHandler>();

        services.AddOptions<MediaPublicUrlOptions>()
            .BindConfiguration(nameof(MediaPublicUrlOptions));

        services.AddValidateOptions<MinIOOptions>();

        services.AddScoped<IStorageService, MinIOStorageService>();
        services.AddOptions<CoffeeCutoutOptions>().BindConfiguration(nameof(CoffeeCutoutOptions))
            .Validate(o => o.IsValid(), "Invalid coffee cutout options.").ValidateOnStart();
        services.AddScoped<CoffeeCutoutJobs>(provider =>
        {
            var db = provider.GetRequiredService<MediaDbContext>();
            var outbox = provider.GetRequiredService<IDbContextOutbox>();
            outbox.Enroll(db);
            return new(db, provider.GetRequiredService<IOptions<CoffeeCutoutOptions>>(),
                provider.GetRequiredService<TimeProvider>(), outbox,
                provider.GetService<ILogger<CoffeeCutoutJobs>>());
        });
        services.AddScoped<CoffeeCutoutRenderer>();
        services.AddScoped<ICoffeeCutoutQueue>(p => p.GetRequiredService<CoffeeCutoutJobs>());
        services.AddScoped<CoffeeCutoutProcessor>();
        services.AddScoped<CoffeeCutoutBackfills>();
        services.AddHttpClient<ICoffeeBackgroundSegmenter, CoffeeBackgroundSegmenter>(http => http.Timeout = TimeSpan.FromSeconds(120))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }).RemoveAllLoggers();
        services.AddHttpClient<ICoffeeCutoutCandidateSource, CoffeeCutoutCandidateClient>(http =>
            { http.BaseAddress = new Uri($"http://{AppResources.ShopsService}"); http.Timeout = TimeSpan.FromSeconds(20); })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers().AddServiceDiscovery();
        services.AddHostedService<CoffeeCutoutWorker>();
        services.AddOptions<CheckInPhotoReadOptions>().BindConfiguration(nameof(CheckInPhotoReadOptions))
            .ValidateDataAnnotations()
            .Validate<IOptions<MinIOOptions>>((reader, storage) => reader.AccessKey != storage.Value.AccessKey,
                "Photo downloads require a separate read-only storage identity.")
            .ValidateOnStart();
        services.AddScoped<ICheckInPhotoReader, CheckInPhotoReader>();
        services.AddScoped<IPhotoBackfillObjectReader, PhotoBackfillObjectReader>();
        services.AddScoped<PhotoBackfillInspector>();
        services.AddScoped<PhotoBackfillRuns>();
        services.AddServiceDiscovery();
        services.AddHttpClient<IEditorialCoverReferenceLookup, EditorialCoverReferenceLookup>(http =>
            {
                http.BaseAddress = new Uri($"http://{AppResources.ShopsService}");
                http.Timeout = TimeSpan.FromSeconds(20);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers()
            .AddServiceDiscovery();
        services.AddHttpClient<ICollectionCoverReferenceLookup, CollectionCoverReferenceLookup>(http =>
            {
                http.BaseAddress = new Uri($"http://{AppResources.ShopsService}");
                http.Timeout = TimeSpan.FromSeconds(20);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers()
            .AddServiceDiscovery();
        services.AddHttpClient<IPhotoBackfillCandidateSource, PhotoBackfillCandidateClient>(http =>
            {
                http.BaseAddress = new Uri($"http://{AppResources.ShopsService}");
                http.Timeout = TimeSpan.FromSeconds(20);
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers()
            .AddServiceDiscovery();
        services.AddOptions<PhotoVariantOptions>().BindConfiguration(nameof(PhotoVariantOptions))
            .ValidateDataAnnotations().Validate(o => o.IsValid(), "Invalid private variant worker configuration.").ValidateOnStart();
        services.AddScoped<IPhotoVariantQueue, PhotoVariantQueue>();
        services.AddScoped<PhotoVariantJobStore>(provider =>
        {
            var db = provider.GetRequiredService<MediaDbContext>();
            var outbox = provider.GetRequiredService<IDbContextOutbox>();
            outbox.Enroll(db);
            return new PhotoVariantJobStore(db, provider.GetRequiredService<IOptions<PhotoVariantOptions>>(), outbox);
        });
        services.AddScoped<PhotoVariantStorage>();
        services.AddScoped<PhotoVariantReads>();
        services.AddScoped<IPhotoVariantReader, PhotoVariantReader>();
        services.AddSingleton<PhotoVariantReadState>();
        services.AddSingleton<PhotoVariantReadMonitor>();
        services.AddHostedService(sp => sp.GetRequiredService<PhotoVariantReadMonitor>());
        services.AddHealthChecks().AddCheck<PhotoVariantReadMonitor>("checkin-private-variants");
        services.AddScoped<PhotoVariantProcessor>();
        services.AddScoped<PhotoVariantCleanup>();
        services.AddHttpClient<PhotoVariantRenderer>(http => http.Timeout = TimeSpan.FromSeconds(25))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers();
        services.AddHostedService<PhotoVariantWorker>();
        services.AddHostedService<PhotoVariantCleanupWorker>();
        services.AddOptions<CoffeeImportAuthOptions>().BindConfiguration(nameof(CoffeeImportAuthOptions))
            .Validate(o => o.Token.Length == 0 || o.Token.Length >= 32).ValidateOnStart();

        // Handlers live in the application assembly, which Wolverine always scans.
        builder.AddWolverine(typeof(InfrastructureExtensions).Assembly, [], [typeof(MediaDbContext)]);

        return builder;
    }

    public static void UseApplication(this WebApplication app)
    {
        app.MapOpenApi();

        app.UseExceptionHandler();
        app.MapHealthChecks("/health");
        app.MapControllers();
    }
}
