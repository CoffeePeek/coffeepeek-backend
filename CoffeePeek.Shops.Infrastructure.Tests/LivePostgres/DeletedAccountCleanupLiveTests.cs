using CoffeePeek.Account.Domain.Entities.RoleAggregate;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Contract.Events.Account;
using CoffeePeek.DeletedAccountCleanup;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Persistence.Data;
using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.Shops.Application.Features.Discovery;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Application.Features.Shelf.DeleteAccountShelf;
using CoffeePeek.Shops.Application.PublicAddresses;
using CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Domain.Aggregates.DiscoveryAggregate;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;
using CoffeePeek.Shops.Domain.Aggregates.ShelfAggregate;
using CoffeePeek.Shops.Infrastructure.Loyalty;
using CoffeePeek.Shops.Persistance.Attribution;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Loyalty;
using CoffeePeek.Shops.Persistance.Menu;
using CoffeePeek.Shops.Persistance.Modules;
using CoffeePeek.Shops.Persistance.Ownership;
using CoffeePeek.ShopsService;
using CoffeePeek.Testing;
using JasperFx.CodeGeneration;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;
using Npgsql;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.Postgresql;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class DeletedAccountCleanupLiveTests : IAsyncLifetime
{
    private static readonly TimeSpan NoWait = TimeSpan.Zero;
    private readonly ShopsLiveDatabase shops = new();
    private readonly DeletedAccountCleanupDatabase accounts = new();
    private readonly List<AccountDeletionRequestedV1> published = [];
    private Guid alive, owner, deleted, barista;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private AccountCleanup Cleanup => new(accounts.ConnectionString, shops.ConnectionString);

    public async ValueTask InitializeAsync()
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        await shops.InitializeAsync();
        await accounts.InitializeAsync();
        await SeedAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await accounts.DisposeAsync();
        await shops.DisposeAsync();
    }

    [Fact]
    public async Task ErasesOnlyDeletedAccounts_AndRepeatChangesNothing()
    {
        var before = await SnapshotAsync();
        var plan = await Cleanup.PreviewAsync(Ct);

        Assert.Null(plan.Refusal);
        Assert.Equal((2, 4), (plan.Accounts, plan.ShopsOwners));
        Assert.True(plan.Deleted.SetEquals([deleted, barista]));
        Assert.Equal(["attribution", "collection settings", "collections", "favorite collection snapshots", "favorites",
            "loyalty", "shelf bags", "shelf settings", "want to try"], plan.Rows.Keys.Order());
        Assert.Equal(before, await SnapshotAsync());

        using var host = Host();
        await host.StartAsync(Ct);
        try
        {
            Assert.Empty((await ApplyAsync(host, 2)).Deleted);
            Assert.Equal(2, published.Count);
            var after = await SnapshotAsync();
            // The permanent deletion mark is the only place that still names the account.
            foreach (var id in new[] { deleted, barista }) Assert.StartsWith("DeletedAccounts ", Assert.Single(RowsOf(after, id)));
            Assert.Equal(RowsOf(before, alive), RowsOf(after, alive));
            // The owner's invitation also names the barista, so that one row does change.
            Assert.Equal(RowsOf(before, owner).Where(x => !x.Contains(barista.ToString())), RowsOf(after, owner).Where(x => !x.StartsWith("LoyaltyStaffInvitations")));

            // The guest's café card stays under a random id, which must not look like one more deleted account.
            await using (var db = shops.Context(false)) Assert.Equal(2, await db.Set<LoyaltyMembership>().CountAsync(Ct));
            Assert.Empty((await ApplyAsync(host, 2)).Deleted);
            Assert.Equal(2, published.Count);
            Assert.Equal(after, await SnapshotAsync());
        }
        finally { await host.StopAsync(CancellationToken.None); }
    }

    [Fact]
    public async Task RefusesEmptyIncompleteOrUnconfirmedInput_AndPublishesNothing()
    {
        await RefusedAsync(2, 1);
        await RefusedAsync(3, 2);
        await RefusedAsync(0, 2);
        await using (var db = accounts.Context()) await db.Users.Where(x => x.Id == alive).ExecuteDeleteAsync(Ct);
        await RefusedAsync(1, 3);
        await using (var db = accounts.Context()) await db.Users.ExecuteDeleteAsync(Ct);
        await RefusedAsync(1, 4);
        Assert.NotNull((await Cleanup.PreviewAsync(Ct)).Refusal);
        Assert.Empty(published);

        Task RefusedAsync(int minimum, int confirmed) => Assert.ThrowsAsync<CleanupRefusedException>(() =>
            Cleanup.ApplyAsync(minimum, confirmed, message => { published.Add(message); return Task.CompletedTask; }, NoWait, Ct));
    }

    [Fact]
    public async Task ReportsWhatIsLeft_WhenShopsDidNotProcessTheEvent()
    {
        var left = await Cleanup.ApplyAsync(2, 2, _ => Task.CompletedTask, NoWait, Ct);
        Assert.True(left.Deleted.SetEquals([deleted, barista]));
    }

    private Task<CleanupPlan> ApplyAsync(IHost host, int confirmed) => Cleanup.ApplyAsync(2, confirmed, async message =>
    {
        published.Add(message);
        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(message, Ct);
    }, NoWait, Ct);

    /// <summary>Runs the handler chain that is generated for production.</summary>
    private IHost Host() => Microsoft.Extensions.Hosting.Host.CreateDefaultBuilder()
        .ConfigureServices(services =>
        {
            services.AddScoped(_ => shops.Context(false));
            services.AddScoped<IUnitOfWork, UnitOfWork<ShopsDbContext>>();
            services.AddDiscoveryModule().AddShelfModule().AddLoyaltyModule();
            services.AddSingleton(Mock.Of<IPublicAddressService>());
            services.AddSingleton(Mock.Of<ICollectionCoverStore>());
            services.AddScoped<IAttributionPrivacyStore>(provider => new AttributionStore(provider.GetRequiredService<ShopsDbContext>(),
                Mock.Of<IAttributionAccountLookup>(), Mock.Of<IAttributionDestinationResolver>(),
                new AttributionSecrets(new EphemeralDataProtectionProvider()), Options.Create(new AttributionOptions()), TimeProvider.System));
        })
        .UseWolverine(options =>
        {
            options.ApplicationAssembly = typeof(InfrastructureExtensions).Assembly;
            options.Discovery.DisableConventionalDiscovery();
            foreach (var handler in new[] { typeof(DeleteAccountShelfHandler), typeof(DeleteShelfProfilePreferenceHandler),
                         typeof(DeleteAccountLoyaltyHandler), typeof(DeleteAccountFavoriteCollectionsHandler), typeof(DeleteAccountFavoritesHandler),
                         typeof(DeleteAccountWantToTryHandler),
                         typeof(DeleteAccountSavedCollectionsHandler), typeof(DeleteAccountAttributionHandler) })
                options.Discovery.IncludeType(handler);
            options.CodeGeneration.TypeLoadMode = TypeLoadMode.Static;
            options.PersistMessagesWithPostgresql(shops.ConnectionString, "wolverine");
            options.Durability.Mode = DurabilityMode.Solo;
            options.UseEntityFrameworkCoreTransactions();
            options.Policies.AutoApplyTransactions();
        }).Build();

    private async Task SeedAsync()
    {
        await using (var db = accounts.Context())
        {
            var role = await db.Roles.FirstOrDefaultAsync(x => x.Name == "User", Ct) ?? db.Roles.Add(Role.Create("User")).Entity;
            var users = new[] { "alive", "owner" }.Select(name => User.Register(name + "@example.test", name, "hash", role)).ToArray();
            db.Users.AddRange(users);
            await db.SaveChangesAsync(Ct);
            (alive, owner) = (users[0].Id, users[1].Id);
        }
        (deleted, barista) = (Guid.NewGuid(), Guid.NewGuid());

        await SeedLoyaltyAsync();
        await using var shopsDb = shops.Context(false);
        var wanted = await shopsDb.Shops.Select(x => x.Id).SingleAsync(Ct);
        foreach (var person in new[] { alive, deleted })
        {
            shopsDb.Add(new WantToTryShop(person, wanted));
            DiscoveryFavorite shop = new(person, "coffee_shop", Guid.NewGuid()), drink = new(person, "drink", Guid.NewGuid());
            var list = SavedCollection.CreateList(person, Guid.NewGuid(), "Private list", null, "private", favorites: [shop]);
            var setting = new SavedCollectionPreference(person);
            setting.Select(list.Id);
            var bag = ShelfBag.Create(Guid.NewGuid(), person, new(null, "Beans", null, null, null, null, null), null, DateTime.UtcNow);
            shopsDb.AddRange(shop, drink, new FavoriteCollection(person, "Shared list", [shop]), list, setting, bag, new ShelfProfilePreference(person),
                new AccountAttribution { UserId = person, UpdatedAtUtc = DateTimeOffset.UtcNow },
                new AttributionObserver { TokenHash = AttributionSecrets.Hash(person.ToString()), UserId = person, SdkDistinctId = person.ToString(),
                    CreatedAtUtc = DateTimeOffset.UtcNow, AllowedUntilUtc = DateTimeOffset.UtcNow });
            shopsDb.Entry(bag).Property(x => x.Position).CurrentValue = 0;
        }
        await shopsDb.SaveChangesAsync(Ct);
    }

    /// <summary>One café with a living and a deleted guest and a deleted barista, whose only trace is the work access.</summary>
    private async Task SeedLoyaltyAsync()
    {
        await using var db = shops.Context(false);
        var city = new City("Cleanup test");
        var shop = ShopsLiveDatabase.NewShop("Cleanup shop", city.Id);
        shop.AssignOwner(owner);
        shop.SetPublicSlug("cleanup-shop");
        var drink = Guid.NewGuid();
        db.AddRange(city, shop, CoffeeDrinkDefinition.CreateWithId(drink, "cleanup-drink", "Латте", "Latte", CoffeeDrinkCategory.Espresso, "", 1));
        await db.SaveChangesAsync(Ct);

        var store = new LoyaltyProgramStore(db, new LoyaltyShopAccess(db), new LoyaltyShopDirectory(db), new LoyaltyDrinkEligibility(db),
            new LoyaltyPageCodec(new EphemeralDataProtectionProvider()), TimeProvider.System);
        var business = await store.CreateBusinessAsync(new(owner, Guid.NewGuid(), "Cleanup", [shop.Id]), Ct);
        var program = await store.CreateProgramAsync(new(owner, business.BusinessId, Guid.NewGuid(),
            new("Card", 6, [drink], [drink], business.PointIds)), Ct);
        await store.PublishProgramAsync(new(owner, business.BusinessId, program.ProgramId, Guid.NewGuid(), 0), Ct);
        foreach (var guest in new[] { alive, deleted }) await store.JoinAsync(new(guest, program.ProgramId, Guid.NewGuid()), Ct);

        var now = DateTime.UtcNow;
        var hash = new string('a', 64);
        var invitation = new LoyaltyStaffInvitation(business.BusinessId, barista, owner, Guid.NewGuid(), hash, hash, "protected", now, now.AddDays(1));
        invitation.Accept(barista, Guid.NewGuid(), now);
        db.AddRange(invitation, new LoyaltyStaffGrant(business.BusinessId, invitation.Id, barista, now));
        await db.SaveChangesAsync(Ct);
    }

    /// <summary>Every row of every Shops table as text, so a forgotten table or an extra change is noticed.</summary>
    private async Task<string> SnapshotAsync()
    {
        await using var connection = await LivePostgresServer.OpenAsync(shops.ConnectionString, Ct);
        var tables = new List<string>();
        await using (var list = new NpgsqlCommand("SELECT tablename FROM pg_tables WHERE schemaname = 'public' ORDER BY 1", connection))
        await using (var reader = await list.ExecuteReaderAsync(Ct))
            while (await reader.ReadAsync(Ct)) tables.Add(reader.GetString(0));
        var lines = new List<string>();
        foreach (var table in tables)
        {
            await using var read = new NpgsqlCommand($"SELECT to_jsonb(t)::text FROM \"{table}\" t ORDER BY 1", connection);
            await using var reader = await read.ExecuteReaderAsync(Ct);
            while (await reader.ReadAsync(Ct)) lines.Add(table + " " + reader.GetString(0));
        }
        return string.Join('\n', lines);
    }

    private static string[] RowsOf(string snapshot, Guid person) =>
        snapshot.Split('\n').Where(x => x.Contains(person.ToString())).ToArray();
}
