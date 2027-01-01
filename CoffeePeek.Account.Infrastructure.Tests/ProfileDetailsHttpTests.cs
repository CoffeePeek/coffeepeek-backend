using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using CoffeePeek.Account.Application.Features.User.UpdateUserProfile.UpdateDetails;
using CoffeePeek.Account.Domain.Entities.RoleAggregate;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Infrastructure.Profiles;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Account.Persistence.Profiles;
using CoffeePeek.AccountService.Controllers;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shared.Web.Handlers;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Wolverine;

namespace CoffeePeek.Account.Infrastructure.Tests;

public sealed class ProfileDetailsHttpTests
{
    [Theory]
    [InlineData("""{"city":" Минск ","instagram":"@peek","threads":"","userId":"00000000-0000-0000-0000-000000000001"}""", true, HttpStatusCode.Accepted)]
    [InlineData("""{"city":"Гродно","instagram":"https://instagram.com/peek","telegram":"a b"}""", true, HttpStatusCode.BadRequest)]
    [InlineData("""{"city":"Гродно"}""", false, HttpStatusCode.Unauthorized)]
    public async Task Patch_WritesOnlyTheCallerAndReportsEveryInvalidField(string body, bool authenticated, HttpStatusCode expected)
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = User.Register("owner@example.com", "owner", "hash", Role.Create("User"));
        owner.UpdateDetails(null, "old", "thr", "tele");
        await using var app = await StartAsync(owner, ct);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        if (authenticated) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test", "owner");

        using var response = await client.PatchAsync("/api/Users/me/details", new StringContent(body, Encoding.UTF8, "application/json"), ct);

        response.StatusCode.Should().Be(expected);
        var saved = (owner.City, owner.Instagram, owner.Threads, owner.Telegram);
        saved.Should().Be(expected == HttpStatusCode.Accepted ? ("Минск", "peek", null, "tele") : (null, "old", "thr", "tele"));
        if (!authenticated) return;
        var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct)).RootElement;
        if (expected == HttpStatusCode.Accepted)
        {
            json.GetProperty("isSuccess").GetBoolean().Should().BeTrue();
            json.GetProperty("data").GetRawText().Should().Be("""{"city":"Минск","instagram":"peek","threads":null,"telegram":"tele"}""");
        }
        else
        {
            json.GetProperty("isSuccess").GetBoolean().Should().BeFalse();
            json.GetProperty("errorCode").GetString().Should().Be("VALIDATION_FAILED");
            json.GetProperty("errors").EnumerateObject().Select(e => e.Name).Should().Equal("instagram", "telegram");
        }
    }

    private static async Task<WebApplication> StartAsync(User owner, CancellationToken ct)
    {
        var users = new Mock<IUserRepository>();
        users.Setup(u => u.GetById(owner.Id, It.IsAny<CancellationToken>())).ReturnsAsync(owner);
        var bus = new Mock<IMessageBus>(MockBehavior.Strict);
        bus.Setup(b => b.InvokeAsync<UpdateEntityResponse<ProfileDetailsResponse>>(It.IsAny<object>(), It.IsAny<CancellationToken>(), null))
            .Returns((object command, CancellationToken token, TimeSpan? _) =>
                UpdateProfileDetailsHandler.Handle((UpdateProfileDetailsCommand)command, users.Object, Mock.Of<IUnitOfWork>(), token));
        var user = new Mock<IUserContext>();
        user.Setup(u => u.GetUserIdOrThrow()).Returns(owner.Id);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing", ApplicationName = typeof(UsersController).Assembly.FullName
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(bus.Object).AddSingleton(user.Object);
        builder.Services.AddExceptionHandler<GlobalExceptionHandler>().AddProblemDetails();
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, TestAuthentication>("test", null);
        builder.Services.AddAuthorization();
        builder.Services.AddControllers().AddApplicationPart(typeof(UsersController).Assembly)
            .AddJsonOptions(o => o.JsonSerializerOptions.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping);
        var app = builder.Build();
        app.UseExceptionHandler();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync(ct);
        return app;
    }

    [Fact]
    public async Task WantToTryCount_IsReadFromShopsWithTheServiceKey()
    {
        var userId = Guid.NewGuid();
        var handler = new StubHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://shops") };
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient("notification-target-shops")).Returns(http);

        var count = await new WantToTryCountClient(factory.Object,
                Microsoft.Extensions.Options.Options.Create(new GatewayAuthOptions { SecretKey = "service-key" }))
            .ReadAsync(userId, TestContext.Current.CancellationToken);

        count.Should().Be(12);
        handler.Request!.RequestUri!.PathAndQuery.Should().Be($"/internal/want-to-try/count?userId={userId}");
        handler.Request.Headers.GetValues(GatewayHeaderConsts.XGatewayAuth).Should().Equal("service-key");
    }

    private sealed class TestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(
            Request.Headers.Authorization == "Test owner"
                ? AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(Scheme.Name)), Scheme.Name))
                : AuthenticateResult.NoResult());
    }

    [Fact]
    public async Task MonthLeaders_AreReadFromShopsWithTheServiceKey()
    {
        var (userId, ahead) = (Guid.NewGuid(), Guid.NewGuid());
        var handler = new StubHandler { Body = $$"""{"days":2,"aheadUserIds":["{{ahead}}"]}""" };
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://shops") };
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient("notification-target-shops")).Returns(http);

        var month = await new CheckInMonthLeadersClient(factory.Object,
                Microsoft.Extensions.Options.Options.Create(new GatewayAuthOptions { SecretKey = "service-key" }))
            .ReadAsync(userId, TestContext.Current.CancellationToken);

        month.Days.Should().Be(2);
        month.AheadUserIds.Should().Equal(ahead);
        handler.Request!.RequestUri!.PathAndQuery.Should().Be($"/internal/check-ins/month-leaders?userId={userId}");
        handler.Request.Headers.GetValues(GatewayHeaderConsts.XGatewayAuth).Should().Equal("service-key");
    }

    [Fact]
    public async Task CityResidents_IgnoreLetterCase_AndLeaveOutOtherCitiesAndClosedAccounts()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new AccountDbContext(new DbContextOptionsBuilder<AccountDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var role = Role.Create("User");
        User Resident(string name, string? city)
        {
            var user = User.Register(name + "@example.com", name, "hash", role);
            user.UpdateDetails(city, null, null, null);
            db.Users.Add(user);
            return user;
        }
        var (same, upper, other, none) = (Resident("same", "Минск"), Resident("upper", " МИНСК "), Resident("other", "Гродно"), Resident("none", null));
        var (deleted, notAsked) = (Resident("deleted", "Минск"), Resident("stranger", "Минск"));
        db.Entry(deleted).Property(u => u.IsSoftDelete).CurrentValue = true;
        await db.SaveChangesAsync(ct);

        var count = await new CityResidentsQuery(db).CountAsync("минск", [same.Id, upper.Id, other.Id, none.Id, deleted.Id], ct);

        count.Should().Be(2, $"{notAsked.Id} was not asked about");
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        public string Body { get; init; } = "12";
        public HttpRequestMessage? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent(Body, Encoding.UTF8, "application/json") });
        }
    }
}
