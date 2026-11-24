using CoffeePeek.Account.Application;
using CoffeePeek.Account.Application.Features.Auth.RegisterUser;
using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.AccountService.Realtime;
using CoffeePeek.AccountService.Routing;
using CoffeePeek.Account.Infrastructure;
using CoffeePeek.Account.Infrastructure.Options;
using CoffeePeek.Account.Infrastructure.Support;
using CoffeePeek.Account.Infrastructure.Consumers;
using CoffeePeek.Account.Persistence;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Shared.Persistence.Extensions;
using CoffeePeek.Shared.Web.Extensions;
using CoffeePeek.Shared.Web.Logging;
using CoffePeek.ServiceDefaults;
using Serilog;
using Resend;

namespace CoffeePeek.AccountService;

public static class InfrastructureExtensions
{
    public static WebApplicationBuilder AddApplication(this WebApplicationBuilder builder)
    {
        builder.AddServiceDataProtection("account");
        builder.AddSerilogLogging("account");
        builder.AddServiceDefaults();
        builder.AddPostgresReadiness<AccountDbContext>();
        builder.WebHost
            .ConfigureWebhost();
        
        var applicationAssembly = typeof(RegisterUserHandler).Assembly;
        var infrastructureAssembly = typeof(CheckinCreatedHandler).Assembly;
        builder.AddWolverine(
            typeof(InfrastructureExtensions).Assembly,
            [applicationAssembly, infrastructureAssembly],
            [typeof(AccountDbContext), typeof(IResend), typeof(IAvatarUploadConfirmation)]);
        
        builder.Services
            .AddApplication()
            .AddInfrastructure()
            .AddPersistence(builder)
            .AddPresentation(builder.Configuration);
        builder.Services.AddOptions<SupportOptions>()
            .BindConfiguration("Support")
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.Services.AddScoped<ISupportEmailSender, SupportEmailSender>();
        
        return builder;
    }

    public static void UseApplication(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.UseCoffeePeekRequestLogging();
        
        app.UseExceptionHandler();
        app.UseMiddleware<CanonicalTokenPathMiddleware>();

        app.UseAuthentication();
        app.UseAuthorization();

        app.MapOpenApi();
        
        app.MapDefaultEndpoints();

        app.MapHub<SessionHub>("/realtime/session");
        app.MapControllers();
    }
}
