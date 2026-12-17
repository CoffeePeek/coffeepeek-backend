using System.Net;
using CoffeePeek.Account.Infrastructure.Admin;
using CoffeePeek.Account.Infrastructure.Options;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OptionsFactory = Microsoft.Extensions.Options.Options;
using Moq;

namespace CoffeePeek.Account.Infrastructure.Tests;

public sealed class AdminStatsClientTests
{
    [Fact]
    public async Task CallerCancellation_PropagatesWithoutLoggingAnUpstreamFailure()
    {
        using var cancellation = new CancellationTokenSource();
        var logs = new Mock<ILogger<AdminStatsClient>>();
        var handler = new Reply((_, token) =>
        {
            cancellation.Cancel();
            return Task.FromCanceled<HttpResponseMessage>(token);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Client(handler, logs.Object).GetPlatformStatsAsync(cancellation.Token));

        Assert.DoesNotContain(logs.Invocations,
            call => call.Method.Name == nameof(ILogger.Log) && (LogLevel)call.Arguments[0] >= LogLevel.Warning);
    }

    [Fact]
    public async Task UpstreamTimeout_StillReturnsUnavailableServicesForAnActiveCaller()
    {
        var handler = new Reply((_, _) => throw new TaskCanceledException("upstream timed out"));

        var result = await Client(handler).GetPlatformStatsAsync(TestContext.Current.CancellationToken);

        Assert.False(result.ShopsAvailable);
        Assert.False(result.ModerationAvailable);
        Assert.Equal(0, result.TotalCoffeeShops);
        Assert.Equal(0, result.PendingModerationShops);
    }

    [Fact]
    public async Task FailedModeration_DoesNotDiscardSuccessfulShopsStatistics()
    {
        var handler = new Reply((request, _) => Task.FromResult(request.RequestUri!.Host == "moderation"
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"isSuccess\":true,\"data\":{\"totalCoffeeShops\":357,\"totalCheckIns\":10}}")
            }));

        var result = await Client(handler).GetPlatformStatsAsync(TestContext.Current.CancellationToken);

        Assert.True(result.ShopsAvailable);
        Assert.False(result.ModerationAvailable);
        Assert.Equal(357, result.TotalCoffeeShops);
        Assert.Equal(10, result.TotalCheckIns);
    }

    private static AdminStatsClient Client(HttpMessageHandler handler, ILogger<AdminStatsClient>? logger = null)
    {
        var clients = new Mock<IHttpClientFactory>();
        clients.Setup(x => x.CreateClient("admin-stats"))
            .Returns(() => new HttpClient(handler, disposeHandler: false));
        return new AdminStatsClient(clients.Object, new HttpContextAccessor(), OptionsFactory.Create(new AdminStatsOptions
        {
            ShopsServiceUrl = "http://shops", ModerationServiceUrl = "http://moderation"
        }), OptionsFactory.Create(new GatewayAuthOptions { SecretKey = "gateway-test" }),
            logger ?? NullLogger<AdminStatsClient>.Instance);
    }

    private sealed class Reply(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> reply)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            reply(request, ct);
    }
}
