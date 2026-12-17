using System.Net;
using System.Net.Http.Json;
using System.Text;
using CoffeePeek.Contract.Dtos.Admin;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.ModerationService.Controllers;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace CoffeePeek.ModerationService.Tests;

public sealed class AdminUserActivityHttpTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    public Task TrustedRequestBindsAndReturnsActivity(int count) => WithServer(async (client, reader) =>
    {
        var ids = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToArray();
        using var response = await client.PostAsJsonAsync("internal/admin/user-activity/edits",
            new AdminUserActivityEditsRequest(ids), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(ids, Assert.Single(reader.Requests));
        Assert.Equal(reader.Result, await response.Content.ReadFromJsonAsync<AdminUserActivityCountsDto[]>(Ct));
    });

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"requestIds\":null}")]
    [InlineData("{\"requestIds\":[\"00000000-0000-0000-0000-000000000000\"]}")]
    public Task InvalidRequestReturnsBadRequestWithoutReadingActivity(string json) => WithServer(async (client, reader) =>
    {
        using var body = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync("internal/admin/user-activity/edits", body, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(reader.Requests);
    });

    [Fact]
    public Task OversizedBatchReturnsBadRequest() => WithServer(async (client, reader) =>
    {
        using var response = await client.PostAsJsonAsync("internal/admin/user-activity/edits",
            new AdminUserActivityEditsRequest(Enumerable.Range(0, 1001).Select(_ => Guid.NewGuid()).ToArray()), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(reader.Requests);
    });

    [Fact]
    public Task DuplicateIdsAreReadOnce() => WithServer(async (client, reader) =>
    {
        var id = Guid.NewGuid();
        using var response = await client.PostAsJsonAsync("internal/admin/user-activity/edits",
            new AdminUserActivityEditsRequest([id, id]), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new[] { id }, Assert.Single(reader.Requests));
    });

    [Fact]
    public Task UntrustedCallerCannotReadActivity() => WithServer(async (client, reader) =>
    {
        client.DefaultRequestHeaders.Remove(GatewayHeaderConsts.XGatewayAuth);
        using var response = await client.PostAsJsonAsync("internal/admin/user-activity/edits",
            new AdminUserActivityEditsRequest([]), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(reader.Requests);
    });

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task WithServer(Func<HttpClient, ActivityReader, Task> test)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddControllers().AddApplicationPart(typeof(InternalAdminUserActivityController).Assembly);
        builder.Services.Configure<GatewayAuthOptions>(options => options.SecretKey = "test-internal-key");
        var reader = new ActivityReader();
        builder.Services.AddSingleton<IAdminUserEditActivityReader>(reader);
        await using var app = builder.Build();
        app.MapControllers();
        await app.StartAsync(Ct);
        using var client = new HttpClient
        {
            BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features
                .Get<IServerAddressesFeature>()!.Addresses.Single())
        };
        client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XGatewayAuth, "test-internal-key");
        await test(client, reader);
        await app.StopAsync(Ct);
    }

    private sealed class ActivityReader : IAdminUserEditActivityReader
    {
        public List<Guid[]> Requests { get; } = [];
        public AdminUserActivityCountsDto[] Result { get; } = [new(Guid.NewGuid(), Edits: 2)];

        public Task<AdminUserActivityCountsDto[]> ReadAsync(Guid[] appliedRequestIds, CancellationToken ct)
        {
            Requests.Add(appliedRequestIds);
            return Task.FromResult(Result);
        }
    }
}
