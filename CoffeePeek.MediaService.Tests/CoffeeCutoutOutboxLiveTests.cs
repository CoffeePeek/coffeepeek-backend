using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Services.CoffeeCutouts;
using CoffeePeek.Testing;
using JasperFx.CodeGeneration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.Postgresql;

namespace CoffeePeek.MediaService.Tests;

[Trait("Category", LivePostgresServer.Category)]
public sealed class CoffeeCutoutOutboxLiveTests(MediaVariantsLiveDatabase fixture) : IClassFixture<MediaVariantsLiveDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TerminalResultAndDurableEventCommitTogether_AndRollBackTogether()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        var probe = new CoffeeCutoutOutboxProbe(async message =>
        {
            await using var db = fixture.Context();
            return message.IsValid() && await db.CoffeeCutoutJobs.AnyAsync(j => j.Id == message.JobId && j.Status == message.Status, Ct);
        });
        using var host = Host.CreateDefaultBuilder().ConfigureServices(services =>
        { services.AddScoped(_ => fixture.Context()); services.AddSingleton(probe); })
            .UseWolverine(o =>
            {
                o.ApplicationAssembly = typeof(CoffeeCutoutOutboxLiveTests).Assembly;
                o.Discovery.DisableConventionalDiscovery(); o.Discovery.IncludeType(typeof(CoffeeCutoutOutboxProbeHandler));
                o.UseRuntimeCompilation(); o.CodeGeneration.TypeLoadMode = TypeLoadMode.Auto;
                o.PersistMessagesWithPostgresql(fixture.ConnectionString, "coffee_cutout_outbox");
                o.Policies.UseDurableLocalQueues(); o.Policies.UseDurableOutboxOnAllSendingEndpoints();
                o.Durability.Mode = DurabilityMode.Solo; o.UseEntityFrameworkCoreTransactions();
            }).Build();
        await host.StartAsync(Ct);
        try
        {
            CoffeeCutoutJob job;
            await using (var seed = fixture.Context())
            {
                var photo = CoffeeCutoutJobsLiveTests.Photo(); seed.Photos.Add(photo); await seed.SaveChangesAsync(Ct);
                using var scope = host.Services.CreateScope();
                var outbox = scope.ServiceProvider.GetRequiredService<IDbContextOutbox>(); outbox.Enroll(seed);
                var jobs = new CoffeeCutoutJobs(seed, Options.Create(new CoffeeCutoutOptions()), TimeProvider.System, outbox);
                await jobs.EnqueueAsync(photo.Id, photo.StorageKey, 0, Ct);
                job = (await jobs.ClaimAsync(Ct))!;
            }
            await using (var failing = new MediaDbContext(new DbContextOptionsBuilder<MediaDbContext>()
                .UseNpgsql(fixture.ConnectionString).AddInterceptors(new PhotoVariantCommitFailure()).Options))
            {
                using var scope = host.Services.CreateScope();
                var outbox = scope.ServiceProvider.GetRequiredService<IDbContextOutbox>(); outbox.Enroll(failing);
                var jobs = new CoffeeCutoutJobs(failing, Options.Create(new CoffeeCutoutOptions()), TimeProvider.System, outbox);
                await Assert.ThrowsAsync<InvalidOperationException>(() => jobs.CompleteAsync(job, null, null, "Fallback", "mask_area", Ct));
            }
            await using (var read = fixture.Context())
                Assert.Equal("Processing", (await read.CoffeeCutoutJobs.SingleAsync(j => j.Id == job.Id, Ct)).Status);
            Assert.False(probe.Results.Reader.TryRead(out _));
            using (var scope = host.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
                var outbox = scope.ServiceProvider.GetRequiredService<IDbContextOutbox>(); outbox.Enroll(db);
                Assert.True(await new CoffeeCutoutJobs(db, Options.Create(new CoffeeCutoutOptions()), TimeProvider.System, outbox)
                    .CompleteAsync(job, null, null, "Fallback", "mask_area", Ct));
            }
            Assert.True(await probe.Results.Reader.ReadAsync(Ct).AsTask().WaitAsync(TimeSpan.FromSeconds(20), Ct));
            Assert.False(probe.Results.Reader.TryRead(out _));
        }
        finally { await host.StopAsync(Ct); }
    }
}
