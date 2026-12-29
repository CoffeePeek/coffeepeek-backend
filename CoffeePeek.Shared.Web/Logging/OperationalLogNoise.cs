using CoffeePeek.Shared.Kernel.Exceptions;
using Serilog.Events;

namespace CoffeePeek.Shared.Web.Logging;

public static class OperationalLogNoise
{
    internal static bool IsExpectedRequestDenial(string service, LogEvent entry)
    {
        if (entry.Level != LogEventLevel.Error || entry.MessageTemplate.Text != "Invocation of {Message} failed!" ||
            entry.Exception is not BaseException { InnerException: null } denial ||
            denial.StatusCode is >= 500 ||
            !entry.Properties.TryGetValue("SourceContext", out var source) ||
            source is not ScalarValue { Value: string category })
            return false;

        // Match known input/business rejections only. Domain failures in background
        // consumers (for example a missing menu catalog entry) remain actionable errors.
        return (service, category, denial) switch
        {
            // AttributionExceptionFilter reports the same rejection with the operation and the failed rule.
            ("shops", _, _) when category.StartsWith("CoffeePeek.Shops.Application.Features.Attribution.", StringComparison.Ordinal) &&
                                 (denial.StatusCode, denial.ErrorCode) is (400, "VALIDATION_FAILED") =>
                denial.GetType().FullName == "CoffeePeek.Shops.Application.Features.Attribution.AttributionException",
            ("shops", "CoffeePeek.Shops.Application.Features.Attribution.TouchAttributionCommand", _) =>
                denial.GetType().FullName == "CoffeePeek.Shops.Application.Features.Attribution.AttributionException" &&
                (denial.StatusCode, denial.ErrorCode) is (401, "OBSERVER_EXPIRED") or (410, "OBSERVER_REVOKED"),
            ("account", "CoffeePeek.Account.Application.Features.User.SelectUsername.SelectUsernameCommand" or
                "CoffeePeek.Account.Application.Features.User.UpdateUserProfile.UpdateUsername.UpdateProfileUsernameCommand", ConflictException) =>
                denial.ErrorCode == "USERNAME_TAKEN" && denial.StatusCode is null or 409,
            ("shops", "CoffeePeek.Shops.Application.Features.Feed.GetCheckInFeedQuery", NotFoundException) =>
                denial.Message is "Feed author not found." or "Feed filter not found.",
            ("shops", "CoffeePeek.Shops.Application.Features.Loyalty.GetPublicLoyaltyProgramQuery" or
                "CoffeePeek.Shops.Application.Features.Loyalty.ScanLoyaltyQrQuery", NotFoundException) =>
                denial.Message == "Loyalty resource not found.",
            ("account", "CoffeePeek.Account.Application.Features.Auth.RegisterUser.RegisterUserCommand", DomainException) =>
                denial.Message is "Username already exists" or "Email already exists" or
                    "Username can only contain letters, numbers, dots, and underscores, and must start with a letter.",
            ("account", "CoffeePeek.Account.Application.Features.Auth.Email.ConfirmEmail.ConfirmEmailCommand", NotFoundException) =>
                denial.Message == "User not found.",
            ("account", "CoffeePeek.Account.Application.Features.Auth.Email.ConfirmEmail.ConfirmEmailCommand", DomainException) =>
                denial.Message is "Token expired." or "Invalid token.",
            ("account", "CoffeePeek.Account.Application.Features.Auth.AppleLogin.AppleLoginCommand" or
                "CoffeePeek.Account.Application.Features.Auth.OAuthLogin.GoogleLoginCommand", UnauthorizedException) =>
                denial.Message == "An account with this email already exists. Please log in with your email and password and link the external provider from your profile settings.",
            ("shops", "CoffeePeek.Shops.Application.Features.CheckIn.CreateUnifiedCheckInCommand", ValidationException) =>
                denial.Message == "Check-ins at the same coffee shop can be created once every 3 hours.",
            _ => false
        };
    }

    internal static bool IsExpectedAccountAuthenticationDenial(string service, LogEvent entry)
    {
        if (service != "account" || entry.Level != LogEventLevel.Error ||
            entry.MessageTemplate.Text != "Invocation of {Message} failed!" ||
            entry.Exception is not UnauthorizedException { InnerException: null } denial ||
            !entry.Properties.TryGetValue("SourceContext", out var source) ||
            source is not ScalarValue { Value: string category })
            return false;

        return (category, denial.Message) is
            ("CoffeePeek.Account.Application.Features.Auth.Login.LoginUserCommand",
                "Email is not confirmed" or "Invalid credentials") or
            ("CoffeePeek.Account.Application.Features.Auth.RefreshToken.RefreshTokenCommand",
                "Invalid refresh token");
    }

    internal static bool IsExpectedOptionalContactWarning(string service, LogEvent entry)
    {
        if (entry.Level != LogEventLevel.Warning ||
            OperationalLogFormatter.GetEventId(entry) != 20606 ||
            !entry.Properties.TryGetValue("SourceContext", out var source) ||
            source is not ScalarValue { Value: "Microsoft.EntityFrameworkCore.Model.Validation" } ||
            !entry.Properties.TryGetValue("entityType", out var type) ||
            type is not ScalarValue { Value: string entityType })
            return false;

        // An all-null contact intentionally materializes as no contact. Keep warnings
        // for every other mapping and warnings from saving an all-null owned object.
        return (service, entityType) is
            ("shops", "RoasterContact") or
            ("moderation", "ModerationRoasterContact" or "ModerationShopContact");
    }

    /// <summary>
    /// The photo storage monitors report the start and the end of an outage themselves, while the container
    /// health check would repeat the same failure every few seconds.
    /// </summary>
    internal static bool IsRepeatedStorageHealthFailure(string service, LogEvent entry) =>
        service == "media" && OperationalLogFormatter.GetEventId(entry) == 103 &&
        entry.Properties.TryGetValue("SourceContext", out var source) &&
        source is ScalarValue { Value: "Microsoft.Extensions.Diagnostics.HealthChecks.DefaultHealthCheckService" } &&
        entry.Properties.TryGetValue("HealthCheckName", out var check) &&
        check is ScalarValue { Value: "checkin-private-storage" or "checkin-private-variants" };

    public static bool IsRoutineInformation(string category, int? eventId) => category switch
    {
        "Wolverine.Configuration.HandlerDiscovery" or
        "Wolverine.RabbitMQ.Internal.RabbitMqListener" or
        "Wolverine.RabbitMQ.Internal.RabbitMqSender" or
        "Wolverine.Runtime.Agents.NodeAgentController" or
        "Wolverine.Runtime.WolverineRuntime" or
        "Wolverine.Transports.ListeningAgent" => true,
        // An anonymous request reached a protected endpoint. Untrusted identity headers use another event.
        "CoffeePeek.Shared.Auth.HeaderAuthenticationHandler" => eventId == 12,
        // Forwarding and response status are already covered for failed requests by the gateway.
        "Yarp.ReverseProxy.Forwarder.HttpForwarder" => eventId is 9 or 56,
        "Yarp.ReverseProxy.Configuration.ConfigProvider.ConfigurationConfigProvider" => eventId == 1,
        // Failed resilience attempts at Warning or above are kept.
        "Polly" => eventId == 3,
        _ => false
    };
}
