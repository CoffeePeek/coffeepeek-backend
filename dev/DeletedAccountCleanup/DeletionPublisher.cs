using CoffeePeek.Contract.Events.Account;
using CoffeePeek.Shared.Persistence;
using JasperFx.CodeGeneration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.RabbitMQ;
using Wolverine.Transports;

namespace CoffeePeek.DeletedAccountCleanup;

/// <summary>
/// Sends the event to the same exchange as Account does. It has no handlers and no message storage on purpose:
/// a second node on a service's storage could take over messages the running service is processing.
/// </summary>
internal sealed class DeletionPublisher(IHost host) : IAsyncDisposable
{
    public static async Task<DeletionPublisher> StartAsync(CancellationToken ct)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        // Having no handlers is intended here.
        builder.Logging.AddFilter("Wolverine.Configuration", LogLevel.Error);
        var rabbit = builder.Configuration.GetRequiredSection(nameof(RabbitMqOptions)).Get<RabbitMqOptions>()!;
        builder.UseWolverine(options =>
        {
            options.Discovery.DisableConventionalDiscovery();
            options.CodeGeneration.TypeLoadMode = TypeLoadMode.Static;
            options.UseRabbitMq(factory =>
                {
                    factory.HostName = rabbit.HostName;
                    factory.Port = rabbit.Port;
                    factory.UserName = rabbit.Username;
                    factory.Password = rabbit.Password;
                    factory.VirtualHost = string.IsNullOrWhiteSpace(rabbit.VirtualHost) ? "/" : rabbit.VirtualHost;
                })
                .AutoProvision()
                // Inline: a broker failure stops the run instead of being retried in memory and lost on exit.
                .UseConventionalRouting(NamingSource.FromHandlerType, routing => routing.ConfigureSending((sender, _) => sender.SendInline()));
        });
        var host = builder.Build();
        await host.StartAsync(ct);
        return new(host);
    }

    public async Task PublishAsync(AccountDeletionRequestedV1 message)
    {
        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().PublishAsync(message);
    }

    public async ValueTask DisposeAsync()
    {
        await host.StopAsync(CancellationToken.None);
        host.Dispose();
    }
}
