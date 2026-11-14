using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Application.Features.User.UpdateUserProfile.UpdateAvatar;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Account.Persistence.Repositories;
using CoffeePeek.Contract.Dtos.Avatars;
using CoffeePeek.Contract.Events;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Testing;
using JasperFx.CodeGeneration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.Postgresql;
using AccountPhoto = CoffeePeek.Account.Domain.Entities.PhotoMetadata;

namespace CoffeePeek.Account.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class AccountAvatarLiveTests(AccountLiveDatabase fixture) : IClassFixture<AccountLiveDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task StaticWolverineAdaptersPersistMediaIdsAndIgnoreDelayedPresignEvents()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        var id = await fixture.RegisterAsync("AvatarReplay", false, Ct);
        var first = new ConfirmedAvatarDto(Guid.NewGuid(), "confirmed/first.png", "first.png", "image/png", 100);
        var second = new ConfirmedAvatarDto(Guid.NewGuid(), "confirmed/second.png", "second.png", "image/png", 100);
        var media = new Mock<IAvatarUploadConfirmation>(MockBehavior.Strict);
        media.Setup(x => x.ConfirmAsync(id, "first", It.IsAny<CancellationToken>())).ReturnsAsync(first);
        media.Setup(x => x.ConfirmAsync(id, "second", It.IsAny<CancellationToken>())).ReturnsAsync(second);
        media.Setup(x => x.ConfirmAsync(id, "missing", It.IsAny<CancellationToken>())).ThrowsAsync(new ValidationException("Missing upload"));

        using var host = Host.CreateDefaultBuilder().ConfigureServices(services =>
        {
            services.AddScoped<AccountDbContext>(_ => fixture.Context(false));
            services.AddScoped<CoffeePeek.Account.Domain.Entities.UserAggregate.IUserRepository, UserRepository>();
            services.AddScoped<CoffeePeek.Account.Domain.Entities.PhotoMetadataAggregate.IPhotoMetadataRepository, PhotoMetadataRepository>();
            services.AddSingleton(media.Object);
        }).UseWolverine(options =>
        {
            options.ApplicationAssembly = typeof(CoffeePeek.AccountService.InfrastructureExtensions).Assembly;
            options.Discovery.DisableConventionalDiscovery();
            options.Discovery.IncludeType(typeof(UpdateUserAvatarRequestHandler));
            options.Discovery.IncludeType(typeof(CoffeePeek.Account.Infrastructure.Consumers.UserPhotoUploadedHandler));
            options.CodeGeneration.TypeLoadMode = TypeLoadMode.Static;
            options.PersistMessagesWithPostgresql(fixture.ConnectionString);
            options.Durability.Mode = DurabilityMode.Solo;
            options.Policies.UseDurableLocalQueues();
            options.Policies.AutoApplyTransactions();
            options.UseEntityFrameworkCoreTransactions();
        }).Build();
        await host.StartAsync(Ct);
        try
        {
            var bus = host.Services.GetRequiredService<IMessageBus>();
            var older = new PhotoUploadedEvent(first.PhotoId, "first", "first.png", "image/png", 100, "User", id, DateTime.UtcNow);
            await bus.InvokeAsync(older, Ct);
            await using (var read = fixture.Context(false))
                Assert.Null((await read.Users.SingleAsync(u => u.Id == id, Ct)).PhotoMetadataId);

            await bus.InvokeAsync<UpdateEntityResponse<AccountPhoto>>(Command("first"), Ct);
            await bus.InvokeAsync<UpdateEntityResponse<AccountPhoto>>(Command("second"), Ct);
            await bus.InvokeAsync<UpdateEntityResponse<AccountPhoto>>(Command("second"), Ct);
            await bus.InvokeAsync(older with { UploadedAt = older.UploadedAt.AddSeconds(-1) }, Ct);
            await bus.InvokeAsync(older, Ct);
            await Assert.ThrowsAsync<ValidationException>(() => bus.InvokeAsync<UpdateEntityResponse<AccountPhoto>>(Command("missing"), Ct));
            await Assert.ThrowsAsync<ConflictException>(() => bus.InvokeAsync<UpdateEntityResponse<AccountPhoto>>(Command("first"), Ct));

            await using var verify = fixture.Context(false);
            var user = await verify.Users.Include(u => u.PhotoMetadata).SingleAsync(u => u.Id == id, Ct);
            Assert.Equal(second.PhotoId, user.PhotoMetadata!.MediaPhotoId);
            Assert.Equal(second.StorageKey, user.PhotoMetadata.StorageKey);
            Assert.Equal(2, await verify.Photos.CountAsync(photo => photo.MediaPhotoId == first.PhotoId || photo.MediaPhotoId == second.PhotoId, Ct));
        }
        finally { await host.StopAsync(Ct); }

        UpdateUserAvatarCommand Command(string key) => new(id, new("input.png", "image/png", key, 100));
    }
}
