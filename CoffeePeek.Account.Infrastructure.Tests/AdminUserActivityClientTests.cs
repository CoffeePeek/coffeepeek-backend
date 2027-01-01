using System.Net;
using System.Net.Http.Json;
using CoffeePeek.Account.Application.Features.Admin.Users;
using CoffeePeek.Account.Infrastructure.Admin;
using CoffeePeek.Account.Infrastructure.Options;
using CoffeePeek.Contract.Dtos.Admin;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Kernel.Exceptions;
using Microsoft.Extensions.Options;
using Moq;

namespace CoffeePeek.Account.Infrastructure.Tests;

public sealed class AdminUserActivityClientTests
{
    private static readonly AdminUserActivityPeriod Period = AdminUserActivityPeriod.Create("all", null, DateTimeOffset.UtcNow);

    [Fact]
    public async Task AllAppliedEditsAreBatchedAndCombinedWithoutTruncationOrPerUserRequests()
    {
        var user = Guid.NewGuid(); var ids = Enumerable.Range(0, 2501).Select(_ => Guid.NewGuid()).ToArray();
        var batches = new List<int>(); var gets = 0;
        using var handler = new Reply(async request =>
        {
            Assert.Equal("test-gateway-secret", request.Headers.GetValues(GatewayHeaderConsts.XGatewayAuth).Single());
            if (request.Method == HttpMethod.Get)
            {
                gets++;
                return Json(new AdminUserActivitySourceDto([new(user, 2, 4, 3)], ids, []));
            }
            var input = await request.Content!.ReadFromJsonAsync<AdminUserActivityEditsRequest>();
            batches.Add(input!.RequestIds.Length);
            return Json(new[] { new AdminUserActivityCountsDto(user, Edits: input.RequestIds.Length) });
        });
        var result = await Client(handler).GetAsync(Period, TestContext.Current.CancellationToken);
        Assert.Equal(1, gets); Assert.Equal(new[] { 1000, 1000, 501 }, batches);
        Assert.Equal(2501, result.Counts[user].Edits); Assert.Equal(2, result.Counts[user].HomeCheckIns); Assert.Equal(4, result.Counts[user].ShopCheckIns);
    }

    [Fact]
    public async Task PublicCountsAreReadFromTheirOwnSourceForTheSamePeriod()
    {
        var month = AdminUserActivityPeriod.Create("month", null, DateTimeOffset.Parse("2027-01-02T10:00:00Z"));
        var (user, sources) = (Guid.NewGuid(), new List<Uri>());
        using var handler = new Reply(request =>
        {
            if (request.Method == HttpMethod.Get) sources.Add(request.RequestUri!);
            return Task.FromResult(request.Method == HttpMethod.Get ? Json(new AdminUserActivitySourceDto([new(user, 1, 2, 3)], [Guid.NewGuid()], []))
                : Json(new[] { new AdminUserActivityCountsDto(user, Edits: 1) }));
        });

        var result = await Client(handler).GetPublicAsync(month, TestContext.Current.CancellationToken);

        Assert.Equal(new(1, 2, 3, 0, 1), result.Counts[user]);
        Assert.Equal("/internal/admin/user-activity/public?toUtc=2027-01-02T10:00:00.0000000Z&fromUtc=2026-12-31T21:00:00.0000000Z",
            Uri.UnescapeDataString(Assert.Single(sources).PathAndQuery));
    }

    [Theory]
    [InlineData("shops")]
    [InlineData("moderation")]
    public async Task AnySourceFailureIsAnErrorRatherThanZeroActivity(string failed)
    {
        using var handler = new Reply(request => Task.FromResult(request.RequestUri!.Host == failed
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : Json(new AdminUserActivitySourceDto([], [], []))));
        await Assert.ThrowsAsync<ServiceUnavailableException>(() => Client(handler).GetAsync(Period, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task MalformedPayloadIsUnavailable()
    {
        using var handler = new Reply(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{invalid}") }));
        await Assert.ThrowsAsync<ServiceUnavailableException>(() => Client(handler).GetAsync(Period, TestContext.Current.CancellationToken));
    }

    private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    private static AdminUserActivityClient Client(HttpMessageHandler handler)
    {
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient("admin-user-activity")).Returns(() => new HttpClient(handler, false));
        return new(factory.Object, Microsoft.Extensions.Options.Options.Create(new AdminStatsOptions { ShopsServiceUrl = "http://shops", ModerationServiceUrl = "http://moderation" }),
            Microsoft.Extensions.Options.Options.Create(new GatewayAuthOptions { SecretKey = "test-gateway-secret" }));
    }
    private sealed class Reply(Func<HttpRequestMessage, Task<HttpResponseMessage>> callback) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => callback(request);
    }
}
