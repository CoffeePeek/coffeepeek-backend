using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Application.Common.Options;
using CoffeePeek.Account.Application.Features.User.SelectUsername;
using CoffeePeek.Account.Application.Features.User.UpdateUserProfile.UpdateUsername;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Web.Handlers;
using System.Text.Json;
using CoffeePeek.AccountService.Controllers;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Wolverine;

namespace CoffeePeek.Account.Infrastructure.Tests;

public sealed class UsernameSelectionHttpTests
{
    private static readonly Guid Owner = Guid.NewGuid();

    [Theory]
    [InlineData("{\"username\":\"Chosen\",\"userId\":\"00000000-0000-0000-0000-000000000001\"}", true, HttpStatusCode.OK)]
    [InlineData("{\"username\":\"\"}", true, HttpStatusCode.BadRequest)]
    [InlineData("{\"username\":\"   \"}", true, HttpStatusCode.BadRequest)]
    [InlineData("{\"username\":null}", true, HttpStatusCode.BadRequest)]
    [InlineData("{}", true, HttpStatusCode.BadRequest)]
    [InlineData("{\"username\":\"Chosen\"}", false, HttpStatusCode.Unauthorized)]
    public async Task MvcPipeline_ValidatesInputAndUsesAuthenticatedOwner(string body, bool authenticated,
        HttpStatusCode expected)
    {
        var ct = TestContext.Current.CancellationToken;
        var bus = new Mock<IMessageBus>(MockBehavior.Strict);
        bus.Setup(x => x.InvokeAsync<UpdateEntityResponse<string>>(
                It.Is<object>(m => m is SelectUsernameCommand && ((SelectUsernameCommand)m).UserId == Owner &&
                    ((SelectUsernameCommand)m).Username == "Chosen"), It.IsAny<CancellationToken>(), null))
            .ReturnsAsync(UpdateEntityResponse<string>.Success("Chosen"));
        var user = new Mock<IUserContext>();
        user.Setup(x => x.GetUserIdOrThrow()).Returns(Owner);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing", ApplicationName = typeof(UsernameSelectionController).Assembly.FullName
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(bus.Object);
        builder.Services.AddSingleton(user.Object);
        builder.Services.AddSingleton(Mock.Of<IProfileAddressService>());
        builder.Services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new PublicAddressOptions { Enabled = false }));
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, TestAuthentication>("test", null);
        builder.Services.AddAuthorization();
        builder.Services.AddControllers().AddApplicationPart(typeof(UsernameSelectionController).Assembly);
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync(ct);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        if (authenticated) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test", "owner");
        using var response = await client.PutAsync("/api/Users/me/username-selection",
            new StringContent(body, Encoding.UTF8, "application/json"), ct);

        Assert.Equal(expected, response.StatusCode);
        if (expected == HttpStatusCode.OK)
            bus.Verify(x => x.InvokeAsync<UpdateEntityResponse<string>>(It.IsAny<object>(),
                It.IsAny<CancellationToken>(), null), Times.Once);
        else
            Assert.Empty(bus.Invocations);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OccupiedNameReturns409WithPreciseCodeForSelectionAndProfileRename(bool rename)
    {
        var ct = TestContext.Current.CancellationToken;
        var bus = new Mock<IMessageBus>(MockBehavior.Strict);
        bus.Setup(x => x.InvokeAsync<UpdateEntityResponse<string>>(It.IsAny<object>(), It.IsAny<CancellationToken>(), null))
            .ThrowsAsync(new ConflictException("Username already exists.", "USERNAME_TAKEN"));
        var user = new Mock<IUserContext>();
        user.Setup(x => x.GetUserIdOrThrow()).Returns(Owner);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing", ApplicationName = typeof(UsernameSelectionController).Assembly.FullName
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(bus.Object);
        builder.Services.AddSingleton(user.Object);
        builder.Services.AddSingleton(Mock.Of<IProfileAddressService>());
        builder.Services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new PublicAddressOptions { Enabled = false }));
        builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
        builder.Services.AddProblemDetails();
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, TestAuthentication>("test", null);
        builder.Services.AddAuthorization();
        builder.Services.AddControllers().AddApplicationPart(typeof(UsernameSelectionController).Assembly);
        await using var app = builder.Build();
        app.UseExceptionHandler();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync(ct);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test", "owner");
        using var request = new HttpRequestMessage(rename ? HttpMethod.Patch : HttpMethod.Put,
            rename ? "/api/Users/me/username" : "/api/Users/me/username-selection")
        {
            Content = new StringContent("{\"username\":\"Taken\"}", Encoding.UTF8, "application/json")
        };
        using var response = await client.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        Assert.Equal("USERNAME_TAKEN", body.RootElement.GetProperty("errorCode").GetString());
        bus.Verify(x => x.InvokeAsync<UpdateEntityResponse<string>>(
            It.Is<object>(message => rename ? message is UpdateProfileUsernameCommand : message is SelectUsernameCommand),
            It.IsAny<CancellationToken>(), null), Times.Once);
    }

    private sealed class TestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(
            Request.Headers.Authorization == "Test owner"
                ? AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, Owner.ToString())], Scheme.Name)), Scheme.Name))
                : AuthenticateResult.NoResult());
    }
}
