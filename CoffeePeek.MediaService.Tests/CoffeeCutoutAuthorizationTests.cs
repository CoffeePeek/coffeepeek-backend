using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Controllers;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Services.CoffeeCutouts;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;
using Wolverine.EntityFrameworkCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using System.Net;

namespace CoffeePeek.MediaService.Tests;

public sealed class CoffeeCutoutAuthorizationTests
{
    [Fact]
    public async Task InternalOperations_RejectUnsignedCallsBeforeAnyDataAccess()
    {
        await using var db = new MediaDbContext(new DbContextOptionsBuilder<MediaDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=unused;Username=unused").Options);
        var candidates = new Mock<ICoffeeCutoutCandidateSource>(MockBehavior.Strict);
        var jobs = new CoffeeCutoutJobs(db, Options.Create(new CoffeeCutoutOptions()), TimeProvider.System, Mock.Of<IDbContextOutbox>());
        var runs = new CoffeeCutoutBackfills(db, jobs, candidates.Object, TimeProvider.System);
        var controller = new InternalCoffeeCutoutBackfillsController(runs, candidates.Object,
            Options.Create(new GatewayAuthOptions { SecretKey = new string('a', 40) }))
            { ControllerContext = new() { HttpContext = new DefaultHttpContext() } };
        var ct = TestContext.Current.CancellationToken; var id = Guid.NewGuid();
        Assert.IsType<UnauthorizedResult>(await controller.Inventory(ct));
        Assert.IsType<UnauthorizedResult>(await controller.Create(ct));
        Assert.IsType<UnauthorizedResult>(await controller.Status(id, ct));
        Assert.IsType<UnauthorizedResult>(await controller.Advance(id, ct));
        Assert.IsType<UnauthorizedResult>(await controller.Control(id, "resume", ct));
        candidates.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task RealHttp_RunControlRoutesAreValidAndRequireTrustedSecret()
    {
        await using var db = new MediaDbContext(new DbContextOptionsBuilder<MediaDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=unused;Username=unused").Options);
        var candidates = Mock.Of<ICoffeeCutoutCandidateSource>(MockBehavior.Strict);
        var jobs = new CoffeeCutoutJobs(db, Options.Create(new CoffeeCutoutOptions()), TimeProvider.System, Mock.Of<IDbContextOutbox>());
        var runs = new CoffeeCutoutBackfills(db, jobs, candidates, TimeProvider.System);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().AddApplicationPart(typeof(InternalCoffeeCutoutBackfillsController).Assembly);
        builder.Services.AddSingleton(runs); builder.Services.AddSingleton(candidates);
        builder.Services.AddSingleton(Options.Create(new GatewayAuthOptions { SecretKey = new string('a', 40) }));
        await using var app = builder.Build(); app.MapControllers();
        await app.StartAsync(TestContext.Current.CancellationToken);
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
            foreach (var operation in new[] { "pause", "resume", "cancel", "retry-failed", "advance" })
            {
                using var response = await client.PostAsync($"/internal/coffee-cutouts/runs/{Guid.NewGuid():D}/{operation}", null, TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            }
        }
        finally { await app.StopAsync(TestContext.Current.CancellationToken); }
    }
}
