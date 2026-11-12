namespace CoffeePeek.Shared.Web.Logging;

public static class OperationalLogNoise
{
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
