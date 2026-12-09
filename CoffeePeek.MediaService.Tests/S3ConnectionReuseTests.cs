using System.Net;
using CoffeePeek.MediaService.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace CoffeePeek.MediaService.Tests;

public sealed class S3ConnectionReuseTests
{
    [Fact]
    public async Task PolicyRedirectFailsWithoutContactingItsDestination()
    {
        var targetCalls = 0;
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        await using var app = builder.Build();
        app.Run(context =>
        {
            if (context.Request.Path == "/target")
            {
                targetCalls++;
                return context.Response.WriteAsync("{\"Statement\":[]}", context.RequestAborted);
            }
            context.Response.StatusCode = 307;
            context.Response.Headers.Location = "/target";
            return Task.CompletedTask;
        });
        var ct = TestContext.Current.CancellationToken;
        await app.StartAsync(ct);
        try
        {
            var endpoint = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = MinioClients.Create(endpoint, "test-reader", "test-only-secret");
            await Assert.ThrowsAnyAsync<Exception>(() => MinioClients.HasNoPolicyAsync(client, "test-private-bucket", ct));
            Assert.Equal(0, targetCalls);
        }
        finally { await app.StopAsync(CancellationToken.None); }
    }

    [Fact]
    public async Task DisposedSdkClientsReuseConnectionsWithoutSharingCredentialsOrCookies()
    {
        var connections = new List<string>();
        var identities = new List<string>();
        var cookies = new List<string>();
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        await using var app = builder.Build();
        app.Run(async context =>
        {
            connections.Add(context.Connection.Id);
            identities.Add(context.Request.Headers.Authorization.ToString());
            cookies.Add(context.Request.Headers.Cookie.ToString());
            context.Response.StatusCode = 404;
            context.Response.Headers.SetCookie = "storage-session=must-not-be-shared; Path=/";
            context.Response.ContentType = "application/xml";
            await context.Response.WriteAsync("<Error><Code>NoSuchBucketPolicy</Code></Error>", context.RequestAborted);
        });
        var ct = TestContext.Current.CancellationToken;
        await app.StartAsync(ct);
        try
        {
            var endpoint = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            for (var index = 0; index < 6; index++)
            {
                using var client = MinioClients.Create(endpoint, $"test-reader-{index}", "test-only-secret");
                Assert.True(await MinioClients.HasNoPolicyAsync(client, "test-private-bucket", ct));
            }

            Assert.Equal(6, connections.Count);
            Assert.Single(connections.Distinct());
            for (var index = 0; index < identities.Count; index++)
                Assert.Contains($"Credential=test-reader-{index}/", identities[index]);
            Assert.All(cookies, Assert.Empty);
        }
        finally { await app.StopAsync(CancellationToken.None); }
    }
}
