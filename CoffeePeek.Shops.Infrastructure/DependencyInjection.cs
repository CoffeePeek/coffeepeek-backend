using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shared.Web.Geocoding;
using CoffeePeek.Shops.Application.Abstractions;
using CoffeePeek.Shops.Application.Features.CheckIn;
using CoffeePeek.Shops.Infrastructure.AppDistribution;
using CoffeePeek.Shops.Application.Services;
using CoffeePeek.Shops.Infrastructure.Account;
using CoffeePeek.Shops.Infrastructure.Consumers;
using CoffeePeek.Shops.Infrastructure.Media;
using CoffeePeek.Shops.Infrastructure.Menu;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Shops.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddYandexGeocoding();
        services.AddOptions<GeminiOptions>().BindConfiguration(nameof(GeminiOptions))
            .ValidateDataAnnotations()
            .Validate(o => Uri.TryCreate(o.BaseUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
                string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment),
                "Gemini BaseUrl must be HTTPS without credentials, query or fragment.")
            .ValidateOnStart();
        var geminiTimeout = configuration.GetValue<int?>("GeminiOptions:TimeoutSeconds") ?? 90;
        services.AddHttpClient("gemini", client =>
            {
                client.Timeout = TimeSpan.FromSeconds(Math.Clamp(geminiTimeout, 30, 180));
                client.DefaultRequestHeaders.UserAgent.ParseAdd("CoffeePeek.ShopsService/1.0");
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers()
            // No automatic retries of billed POSTs or pipeline logging of legacy query credentials.
            .RemoveAllResilienceHandlers();
        services.AddHostedService<CoffeePeek.Shops.Infrastructure.Observability.ShopsDurabilityMetrics>();
        services.AddHostedService<AppDownloadRedirectRetentionService>();
        CoffeePeek.Shops.Infrastructure.Attribution.AttributionDeliveryModule.AddAttributionDelivery(services);
        services.AddHttpClient("account-user-lookup", client =>
        {
            client.BaseAddress = new Uri($"http://{AppResources.AccountService}");
            // Aspire AddStandardResilienceHandler() retries for ~30s; HttpClient.Timeout wraps that pipeline.
            client.Timeout = Timeout.InfiniteTimeSpan;
        });
        services.AddHttpClient(MediaUploadedPhotoLookup.HttpClientName, client =>
        {
            // Hostname is the Aspire resource name; production compose maps it via services__* env vars.
            client.BaseAddress = new Uri($"http://{AppResources.MediaService}");
            // Photo ownership must be verified before accepting a check-in. Fail with the existing
            // 503 promptly when Media is unavailable instead of waiting for the default retry budget.
            client.Timeout = TimeSpan.FromSeconds(5);
        });

        var timeoutRaw = configuration.GetSection(nameof(OpenAiOptions))["TimeoutSeconds"];
        var openAiTimeoutSeconds = int.TryParse(timeoutRaw, out var parsedTimeout)
            ? parsedTimeout
            : 90;

        services.AddHttpClient("openai", (sp, client) =>
        {
            var timeout = sp.GetRequiredService<IOptions<OpenAiOptions>>().Value.TimeoutSeconds;
            // Resilience pipeline owns the deadline; keep HttpClient.Timeout at or above it.
            client.Timeout = TimeSpan.FromSeconds(Math.Clamp(timeout, 30, 180) + 10);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("CoffeePeek.ShopsService/1.0");
        }).ConfigurePrimaryHttpMessageHandler(sp =>
        {
            var settings = sp.GetRequiredService<IOptions<OpenAiOptions>>().Value;
            var handler = new SocketsHttpHandler();
            var proxy = OpenAiProxy.Create(settings.ProxyUrl);
            if (proxy is not null)
            {
                handler.UseProxy = true;
                handler.Proxy = proxy;
                sp.GetRequiredService<ILoggerFactory>()
                    .CreateLogger("CoffeePeek.Shops.Infrastructure.Menu.OpenAiProxy")
                    .LogInformation(
                        "OpenAI HTTP client using proxy {Proxy}",
                        OpenAiProxy.DisplayHost(settings.ProxyUrl));
            }

            return handler;
        })
        // Aspire AddStandardResilienceHandler() defaults to 10s/attempt and 30s total,
        // which aborts OpenAI vision (menu photos) long before OpenAiOptions.TimeoutSeconds.
        .RemoveAllResilienceHandlers()
        .AddStandardResilienceHandler(options => ApplyOpenAiResilience(options, openAiTimeoutSeconds));

        services.AddHttpClient("menu-photos", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(20);
        });

        services.AddHttpClient("attribution-account", client =>
        {
            client.BaseAddress = new Uri($"http://{AppResources.AccountService}");
            client.Timeout = TimeSpan.FromSeconds(5);
        }).RemoveAllLoggers().RemoveAllResilienceHandlers();
        services.AddScoped<CoffeePeek.Shops.Application.Features.Attribution.IAttributionAccountLookup,
            CoffeePeek.Shops.Infrastructure.Attribution.AttributionAccountLookup>();
        services.AddScoped<IUserExistenceLookup, AccountUserExistenceLookup>();
        services.AddDataProtection();
        services.AddSingleton<CoffeePeek.Shops.Application.Features.Loyalty.ILoyaltyPageCodec, CoffeePeek.Shops.Infrastructure.Loyalty.LoyaltyPageCodec>();
        services.AddSingleton<CoffeePeek.Shops.Application.Features.Loyalty.ILoyaltyInvitationTokens, CoffeePeek.Shops.Infrastructure.Loyalty.LoyaltyInvitationTokens>();
        services.AddSingleton<CoffeePeek.Shops.Application.Features.Loyalty.ILoyaltyVisitCodes, CoffeePeek.Shops.Infrastructure.Loyalty.LoyaltyVisitCodes>();
        services.AddSingleton<CoffeePeek.Shops.Application.Features.Loyalty.ILoyaltyPresentationTokens, CoffeePeek.Shops.Infrastructure.Loyalty.LoyaltyPresentationTokens>();
        services.AddScoped<CoffeePeek.Shared.Auth.PublicAddressHttpClient>();
        services.AddScoped<IProfileAddressLookup, AccountProfileAddressLookup>();
        services.AddScoped<IAuthorVisibilityLookup, AccountAuthorVisibilityLookup>();
        services.AddSingleton<ICheckInPhotoVisibilityCache, CheckInPhotoVisibilityCache>();
        services.AddScoped<IUploadedPhotoLookup, MediaUploadedPhotoLookup>();
        services.AddScoped<MediaCheckInPhotoClient>();
        services.AddScoped<OwnershipEvidenceClient>();
        services.AddScoped<CoffeePeek.Shops.Application.Features.Ownership.IOwnershipEvidencePhotos, OwnershipEvidenceClient>();
        services.AddScoped<MediaShelfBagPhotoClient>();
        services.AddScoped<CoffeePeek.Shops.Application.Features.EditorialCollections.IEditorialCollectionCoverStore, MediaEditorialCollectionCoverClient>();
        services.AddScoped<MediaCollectionCoverClient>();
        services.AddScoped<CoffeePeek.Shops.Application.Features.Discovery.ICollectionCoverStore, MediaCollectionCoverClient>();
        services.AddScoped<CoffeePeek.Shops.Application.Features.Shelf.IShelfBagPhotoStore, MediaShelfBagPhotoClient>();
        var visionProvider = configuration["MenuVision:Provider"] ?? "OpenAI";
        if (visionProvider is not ("OpenAI" or "Gemini"))
            throw new InvalidOperationException("MenuVision:Provider must be OpenAI or Gemini.");
        services.AddScoped<OpenAiMenuVisionParser>();
        services.AddScoped<GeminiMenuVisionParser>();
        services.AddScoped<IMenuVisionParser>(sp => visionProvider == "Gemini"
            ? sp.GetRequiredService<GeminiMenuVisionParser>()
            : sp.GetRequiredService<OpenAiMenuVisionParser>());
        services.AddScoped<IMenuPhotoDownloader, HttpMenuPhotoDownloader>();
        services.AddScoped<ModerationShopApproveHandler>();
        services.AddScoped<ICreateRoasterFromModerationService, CreateRoasterFromModerationService>();
        services.AddScoped<ModerationRoasterApproveHandler>();
        services.AddScoped<ShopChangeRequestApprovedHandler>();

        return services;
    }

    internal static void ApplyOpenAiResilience(HttpStandardResilienceOptions options, int timeoutSeconds)
    {
        var attempt = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 30, 180));
        options.AttemptTimeout.Timeout = attempt;
        options.TotalRequestTimeout.Timeout = attempt + TimeSpan.FromSeconds(5);
        // StandardResilienceHandler rejects MaxRetryAttempts = 0 (shops failed to boot).
        // Keep a single retry for fast 5xx; the long AttemptTimeout still covers vision.
        options.Retry.MaxRetryAttempts = 1;
        // Vision calls are POSTs and billed per attempt; a retry after a timeout is billed and then cut off by the
        // 5 s left in TotalRequestTimeout anyway. Never retry them in the HTTP pipeline.
        options.Retry.DisableForUnsafeHttpMethods();
        options.CircuitBreaker.SamplingDuration = TimeSpan.FromTicks(attempt.Ticks * 2) + TimeSpan.FromSeconds(1);
        options.CircuitBreaker.MinimumThroughput = 20;
    }
}
