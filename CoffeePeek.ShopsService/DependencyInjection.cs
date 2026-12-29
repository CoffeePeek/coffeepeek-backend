using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Extensions;
using CoffeePeek.Shared.Web;
using CoffeePeek.Shared.Web.Extensions;
using CoffeePeek.Shared.Web.Handlers;
using CoffeePeek.ShopsService.Discovery;
using CoffeePeek.ShopsService.Handlers;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace CoffeePeek.ShopsService;

public static class DependencyInjection
{
    public static IServiceCollection AddPresentation(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<Controllers.Loyalty.LoyaltyPresentationLimits>();
        services.AddSingleton<Controllers.Loyalty.LoyaltyOrderRateLimits>();
        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer<BearerSecurityTransformer>();
            options.AddOperationTransformer<SavedCollectionHeadersTransformer>();
            // ASP.NET Core 10.0.5 does not infer controller operation deprecation from Obsolete.
            options.AddOperationTransformer((operation, context, _) =>
            {
                if (context.Description.ActionDescriptor is ControllerActionDescriptor action &&
                    action.MethodInfo.IsDefined(typeof(ObsoleteAttribute), inherit: true))
                    operation.Deprecated = true;
                return Task.CompletedTask;
            });
        });

        services.AddControllersModule();
        services.AddControllers().AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new CoffeePeek.Contract.Dtos.Attribution.AttributionUnionConverterFactory()));
        services.Configure<Microsoft.AspNetCore.Mvc.MvcOptions>(options =>
            options.Filters.Add<CoffeePeek.ShopsService.Discovery.DiscoveryExceptionFilter>());
        services.Configure<Microsoft.AspNetCore.Mvc.ApiBehaviorOptions>(options =>
        {
            var previous = options.InvalidModelStateResponseFactory;

            options.InvalidModelStateResponseFactory = context =>
            {
                if (context.ActionDescriptor is ControllerActionDescriptor { ControllerName: "LoyaltyOrders" })
                    return new Microsoft.AspNetCore.Mvc.BadRequestObjectResult(new CoffeePeek.Shared.Kernel.Response.ErrorResponse(
                        "Invalid order input.", "INVALID_REQUEST"));
                // Attribution v1 never returns deserializer messages containing request values.
                if (context.ActionDescriptor is ControllerActionDescriptor action &&
                    typeof(CoffeePeek.ShopsService.Controllers.AttributionControllerBase).IsAssignableFrom(action.ControllerTypeInfo))
                {
                    CoffeePeek.ShopsService.Middleware.AttributionExceptionFilter.LogInvalidModel(context);
                    return new Microsoft.AspNetCore.Mvc.BadRequestObjectResult(new CoffeePeek.Shared.Kernel.Response.ErrorResponse("Invalid attribution request.", "VALIDATION_FAILED"));
                }
                if (!CoffeePeek.ShopsService.Discovery.DiscoveryExceptionFilter.IsDiscoveryAction(context.ActionDescriptor))
                    return previous(context);
                var errors = context.ModelState.Where(e => e.Value?.Errors.Count > 0).ToDictionary(e => e.Key,
                    e => e.Value!.Errors.Select(error => string.IsNullOrWhiteSpace(error.ErrorMessage) ? "Invalid value." : error.ErrorMessage).ToArray());
                var code = context.ActionDescriptor is ControllerActionDescriptor { ControllerName: "SavedCollections" }
                    ? "INVALID_COLLECTION" : "INVALID_FILTER";
                return new Microsoft.AspNetCore.Mvc.BadRequestObjectResult(new CoffeePeek.Shared.Kernel.Response.ErrorResponse(
                    "Invalid request.", code, errors)
                {
                    StatusCode = 400
                });
            };
        });
        services.AddOptions<CoffeePeek.Shared.Kernel.Options.CoffeeImportAuthOptions>()
            .BindConfiguration(nameof(CoffeePeek.Shared.Kernel.Options.CoffeeImportAuthOptions))
            .Validate(o => o.Token.Length == 0 || o.Token.Length >= 32).ValidateOnStart();
        services.AddResponseCaching();
        services.AddHeaderUserContext(configuration);

        // Authorization policies (JWT validation happens in Gateway)
        services.AddAuthorizationBuilder()
            .AddPolicy(RoleConsts.Admin, policy => policy.RequireRole(RoleConsts.Admin))
            .AddPolicy(RoleConsts.Owner, policy => policy.RequireRole(RoleConsts.Owner))
            .AddPolicy(RoleConsts.User, policy => policy.RequireRole(RoleConsts.User))
            .AddPolicy(RoleConsts.Moderator, policy => policy.RequireRole(RoleConsts.Moderator, RoleConsts.Admin))
            .AddPolicy(RoleConsts.Employee, policy => policy.RequireRole(RoleConsts.Employee))
            .AddPolicy(RoleConsts.Roaster, policy => policy.RequireRole(RoleConsts.Roaster));

        services.AddExceptionHandler<CityReferenceExceptionHandler>();
        services.AddExceptionHandler<ShopEquipmentExceptionHandler>();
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
