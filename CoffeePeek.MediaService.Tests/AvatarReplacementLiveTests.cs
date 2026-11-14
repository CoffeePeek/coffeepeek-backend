using CoffeePeek.Contract.Events;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Consumers;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Events;
using CoffeePeek.MediaService.Repositories;
using CoffeePeek.MediaService.Services;
using CoffeePeek.MediaService.Services.Variants;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Persistence.Data;
using CoffeePeek.Testing;
using JasperFx;
using JasperFx.CodeGeneration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.Postgresql;

namespace CoffeePeek.MediaService.Tests;

[Trait("Category", LivePostgresServer.Category)]
public sealed class AvatarReplacementLiveTests(MediaVariantsLiveDatabase fixture) : IClassFixture<MediaVariantsLiveDatabase>
{
    [Fact]
    public async Task OutOfOrderWolverineReplaysDeleteOnlyReplacedAvatars()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        var ct = TestContext.Current.CancellationToken;
        var owner = Guid.NewGuid();
        var old = PhotoMetadata.Pending("first.png", "image/png", "confirmed/first.png", 100, BucketType.User, OwnerType.User, owner);
        var intermediate = PhotoMetadata.Pending("second.png", "image/png", "confirmed/second.png", 100, BucketType.User, OwnerType.User, owner);
        var current = PhotoMetadata.Pending("third.png", "image/png", "confirmed/third.png", 100, BucketType.User, OwnerType.User, owner);
        old.Status = intermediate.Status = current.Status = PhotoStatus.Confirmed;
        old.OriginalStorageKey = "uploads/first.png";
        await using (var seed = fixture.Context())
        {
            seed.Photos.AddRange(old, intermediate, current);
            await seed.SaveChangesAsync(ct);
        }

        var storage = new Mock<IStorageService>(MockBehavior.Strict);
        storage.Setup(x => x.Delete(old.StorageKey, BucketType.User, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        storage.Setup(x => x.Delete(old.OriginalStorageKey, BucketType.User, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        storage.Setup(x => x.Delete(intermediate.StorageKey, BucketType.User, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        using var host = Host.CreateDefaultBuilder().ConfigureServices(services =>
        {
            services.AddScoped<MediaDbContext>(_ => fixture.Context());
            services.AddScoped<IPhotoRepository, PhotoRepository>();
            services.AddScoped<IUnitOfWork, UnitOfWork<MediaDbContext>>();
            services.AddScoped<IPhotoVariantQueue, PhotoVariantQueue>();
            services.AddSingleton(storage.Object);
        }).UseWolverine(options =>
        {
            options.ApplicationAssembly = typeof(AvatarReplacementLiveTests).Assembly;
            options.Discovery.DisableConventionalDiscovery();
            options.Discovery.IncludeType(typeof(PhotoReplacedHandler));
            options.Discovery.IncludeType(typeof(DeletePhotoHandler));
            options.UseRuntimeCompilation();
            options.CodeGeneration.TypeLoadMode = TypeLoadMode.Auto;
            options.PersistMessagesWithPostgresql(fixture.ConnectionString);
            options.Durability.Mode = DurabilityMode.Solo;
            options.Policies.UseDurableLocalQueues();
            options.Policies.AutoApplyTransactions();
            options.UseEntityFrameworkCoreTransactions();
        }).Build();
        await host.StartAsync(ct);
        try
        {
            var bus = host.Services.GetRequiredService<IMessageBus>();
            var firstReplacement = new AvatarReplacedEvent(owner, old.Id, old.StorageKey, intermediate.Id);
            var secondReplacement = new AvatarReplacedEvent(owner, intermediate.Id, intermediate.StorageKey, current.Id);
            await bus.InvokeAsync(secondReplacement, ct);
            await Task.WhenAll(bus.InvokeAsync(firstReplacement, ct), bus.InvokeAsync(firstReplacement, ct));
            using (var wait = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                wait.CancelAfter(TimeSpan.FromSeconds(15));
                while (true)
                {
                    await using var read = fixture.Context();
                    if (await read.Photos.CountAsync(x => (x.Id == old.Id || x.Id == intermediate.Id)
                            && x.Status == PhotoStatus.Deleted, wait.Token) == 2)
                        break;
                    await Task.Delay(50, wait.Token);
                }
            }
            await bus.InvokeAsync(new DeletePhotoFromStorageEvent(old.Id, old.StorageKey), ct);
            await bus.InvokeAsync(secondReplacement, ct);
            await bus.InvokeAsync(firstReplacement, ct);
            await bus.InvokeAsync(new PhotoReplacedEvent(current.Id, current.StorageKey, Guid.NewGuid(), "User", owner, DateTime.UtcNow), ct);

            await using var verify = fixture.Context();
            Assert.Equal(PhotoStatus.Deleted, (await verify.Photos.SingleAsync(x => x.Id == old.Id, ct)).Status);
            Assert.Equal(PhotoStatus.Deleted, (await verify.Photos.SingleAsync(x => x.Id == intermediate.Id, ct)).Status);
            Assert.Equal(PhotoStatus.Confirmed, (await verify.Photos.SingleAsync(x => x.Id == current.Id, ct)).Status);
            storage.Verify(x => x.Delete(old.StorageKey, BucketType.User, It.IsAny<CancellationToken>()), Times.Once);
            storage.Verify(x => x.Delete(old.OriginalStorageKey, BucketType.User, It.IsAny<CancellationToken>()), Times.Once);
            storage.Verify(x => x.Delete(intermediate.StorageKey, BucketType.User, It.IsAny<CancellationToken>()), Times.Once);
            storage.VerifyNoOtherCalls();
        }
        finally { await host.StopAsync(ct); }
    }
}
