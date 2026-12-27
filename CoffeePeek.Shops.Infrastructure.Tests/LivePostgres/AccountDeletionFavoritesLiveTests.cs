using CoffeePeek.Contract.Events.Account;
using CoffeePeek.Shops.Application.Features.Discovery;
using CoffeePeek.Shops.Application.PublicAddresses;
using CoffeePeek.Shops.Domain.Aggregates.DiscoveryAggregate;
using CoffeePeek.Shops.Persistance.Discovery;
using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using Wolverine;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class AccountDeletionFavoritesLiveTests : IClassFixture<ShopsLiveDatabase>
{
    private static readonly string[] Kinds = ["coffee_shop", "drink", "roaster"];
    private readonly ShopsLiveDatabase fixture;

    public AccountDeletionFavoritesLiveTests(ShopsLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }

    [Fact]
    public async Task RepeatedDeletionEvent_RemovesOnlyTheDeletedOwnersFavorites()
    {
        var ct = TestContext.Current.CancellationToken;
        var deleted = Guid.NewGuid();
        var other = Guid.NewGuid();
        await using (var seed = fixture.Context(false))
        {
            foreach (var kind in Kinds)
            {
                var entityId = Guid.NewGuid();
                seed.DiscoveryFavorites.AddRange(new DiscoveryFavorite(deleted, kind, entityId),
                    new DiscoveryFavorite(other, kind, entityId));
            }
            await seed.SaveChangesAsync(ct);
        }

        using var host = new ShopsDirectWriteBoundaryLiveTests(fixture).CreateHost(services =>
        {
            services.AddSingleton(Mock.Of<IPublicAddressService>());
            services.AddScoped<IDiscoveryFavoritesStore, DiscoveryFavoritesStore>();
        }, typeof(DeleteAccountFavoritesHandler));
        await host.StartAsync(ct);
        try
        {
            var bus = host.Services.GetRequiredService<IMessageBus>();
            var message = new AccountDeletionRequestedV1(Guid.NewGuid(), deleted, DateTime.UtcNow);
            for (var delivery = 0; delivery < 2; delivery++)
            {
                await bus.InvokeAsync(message, ct);
                Assert.Empty(await KindsAsync(deleted));
                Assert.Equal(Kinds, await KindsAsync(other));
            }
        }
        finally { await host.StopAsync(CancellationToken.None); }

        async Task<string[]> KindsAsync(Guid user)
        {
            await using var read = fixture.Context(false);
            return (await read.DiscoveryFavorites.Where(f => f.UserId == user).Select(f => f.Kind).ToArrayAsync(ct))
                .Order(StringComparer.Ordinal).ToArray();
        }
    }
}
