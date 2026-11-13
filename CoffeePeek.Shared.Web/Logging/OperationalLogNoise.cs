using CoffeePeek.Shared.Kernel.Exceptions;
using Serilog.Events;

namespace CoffeePeek.Shared.Web.Logging;

public static class OperationalLogNoise
{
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

    public static bool IsRoutineInformation(string category, int? eventId) => category switch
    {
        "Wolverine.Configuration.HandlerDiscovery" or
        "Wolverine.RabbitMQ.Internal.RabbitMqListener" or
        "Wolverine.Runtime.Agents.NodeAgentController" or
        "Wolverine.Runtime.WolverineRuntime" or
        "Wolverine.Transports.ListeningAgent" => true,
        // Forwarding and response status are already covered for failed requests by the gateway.
        "Yarp.ReverseProxy.Forwarder.HttpForwarder" => eventId is 9 or 56,
        "Yarp.ReverseProxy.Configuration.ConfigProvider.ConfigurationConfigProvider" => eventId == 1,
        // Failed resilience attempts at Warning or above are kept.
        "Polly" => eventId == 3,
        _ => false
    };
}
