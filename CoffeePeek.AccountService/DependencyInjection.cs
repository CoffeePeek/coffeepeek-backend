using CoffeePeek.AccountService.Realtime;
using CoffeePeek.Account.Application.Features.Newsletter;
using CoffeePeek.Account.Infrastructure.Newsletter;
using Microsoft.Extensions.Options;
using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Account.Infrastructure.Notifications;
using CoffeePeek.Account.Infrastructure.Media;
using CoffeePeek.Shared.Kernel;
using Microsoft.Extensions.Http.Resilience;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Extensions;
using CoffeePeek.Shared.Web;
using CoffeePeek.Shared.Web.Extensions;
using CoffeePeek.Shared.Web.Handlers;

namespace CoffeePeek.AccountService;

public static class DependencyInjection
{
    public static IServiceCollection AddPresentation(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddTrustedProxyForwarding(configuration);
        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer<BearerSecurityTransformer>();
        });

        services.AddControllersModule();
        services.AddSignalR();
        services.AddOptions<NewsletterOptions>().BindConfiguration("Newsletter")
            .Validate(o => !o.Enabled || o.IsConfigured, "Newsletter requires a segment, API key and signing secret.")
            .ValidateOnStart();
        services.AddHttpClient<INewsletterContacts, ResendNewsletterContacts>((sp, http) =>
        {
            var options = sp.GetRequiredService<IOptions<NewsletterOptions>>().Value;
            http.BaseAddress = new Uri("https://api.resend.com/");
            http.Timeout = TimeSpan.FromSeconds(8);
            if (options.Enabled) http.DefaultRequestHeaders.Authorization = new("Bearer", options.ApiKey);
        })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers()
            .RemoveAllResilienceHandlers();
        services.AddHostedService<Notifications.NewsletterWorker>();
        services.AddScoped<ISessionTerminationNotifier, SignalRSessionTerminationNotifier>();
        services.AddHostedService<CoffeePeek.AccountService.Notifications.PushNotificationWorker>();
        services.AddHostedService<Notifications.StreakNotificationWorker>();
        services.AddHttpClient<IStreakPushSender, FcmStreakSender>(client => client.Timeout = TimeSpan.FromSeconds(20))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers().RemoveAllResilienceHandlers();
        services.AddHttpClient<IPushSender, FcmPushSender>(client => client.Timeout = TimeSpan.FromSeconds(20))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
            .RemoveAllLoggers()
            .RemoveAllResilienceHandlers();

        services.AddHeaderUserContext(configuration);
        services.AddHttpClient<IAvatarUploadConfirmation, MediaAvatarUploadConfirmation>(client =>
        {
            client.BaseAddress = new Uri($"http://{AppResources.MediaService}");
            client.Timeout = TimeSpan.FromSeconds(15);
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllResilienceHandlers();

        services.AddAuthorizationBuilder()
            .AddPolicy(RoleConsts.Admin, policy => policy.RequireRole(RoleConsts.Admin))
            .AddPolicy(RoleConsts.Moderator, policy => policy.RequireRole(RoleConsts.Moderator, RoleConsts.Admin))
            .AddPolicy(RoleConsts.User, policy => policy.RequireRole(RoleConsts.User));

        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.AddProblemDetails();

        return services;
    }

    public static IWebHostBuilder ConfigureWebhost(this IWebHostBuilder builder)
    {
        builder.ConfigureEnvironment();
        return builder;
    }
}
