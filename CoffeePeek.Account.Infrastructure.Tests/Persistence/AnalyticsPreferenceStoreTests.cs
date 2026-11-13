using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Analytics;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CoffeePeek.Account.Infrastructure.Tests.Persistence;

public sealed class AnalyticsPreferenceStoreTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static DbContextOptions<AccountDbContext> Options() =>
        new DbContextOptionsBuilder<AccountDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

    [Fact]
    public async Task DisabledPreferenceSurvivesANewContextAndLegacyImportCannotOverrideIt()
    {
        var options = Options();
        Guid account;
        await using (var db = new AccountDbContext(options))
        {
            var user = User.CreateExternal("test@example.com", "Google", "A");
            account = user.Id;
            db.Users.Add(user);
            await db.SaveChangesAsync(Ct);
            var store = new AnalyticsPreferenceStore(db);
            Assert.True((await store.GetAsync(account, Ct)).Enabled);
            Assert.False((await store.SetAsync(account, false, false, Ct)).Enabled);
        }
        await using var reopened = new AccountDbContext(options);
        var restored = new AnalyticsPreferenceStore(reopened);
        Assert.False((await restored.GetAsync(account, Ct)).Enabled);
        Assert.False((await restored.SetAsync(account, true, true, Ct)).Enabled);
        Assert.True((await restored.SetAsync(account, true, false, Ct)).Enabled);
    }

    [Fact]
    public async Task AccountsAreIndependentAndMissingAccountsAreRejected()
    {
        await using var db = new AccountDbContext(Options());
        var first = User.CreateExternal("first@example.com", "Google", "A");
        var second = User.CreateExternal("second@example.com", "Apple", "B");
        db.Users.AddRange(first, second);
        await db.SaveChangesAsync(Ct);
        var store = new AnalyticsPreferenceStore(db);
        await store.SetAsync(first.Id, false, true, Ct);
        Assert.True((await store.GetAsync(second.Id, Ct)).Enabled);
        await Assert.ThrowsAsync<NotFoundException>(() => store.SetAsync(Guid.NewGuid(), true, false, Ct));
    }

    [Fact]
    public async Task LateInitializationCannotOverwriteAConcurrentExplicitRefusal()
    {
        var options = Options();
        await using var current = new AccountDbContext(options);
        var user = User.CreateExternal("race@example.com", "Google", "A");
        current.Users.Add(user);
        await current.SaveChangesAsync(Ct);
        await using var stale = new AccountDbContext(options);
        await stale.Users.SingleAsync(Ct);
        await new AnalyticsPreferenceStore(current).SetAsync(user.Id, false, false, Ct);
        await Assert.ThrowsAsync<ConflictException>(() =>
            new AnalyticsPreferenceStore(stale).SetAsync(user.Id, true, true, Ct));
    }

    [Fact]
    public void PostgresModelHasTrueDefaultButStillWritesAnExplicitFalse()
    {
        using var db = new AccountDbContext(new DbContextOptionsBuilder<AccountDbContext>()
            .UseNpgsql("Host=localhost;Database=unused;Username=unused").Options);
        var model = db.Model.FindEntityType(typeof(User))!;
        var enabled = model.FindProperty(nameof(User.AnalyticsEnabled))!;
        Assert.Equal(true, enabled.GetDefaultValue());
        Assert.Equal(ValueGenerated.Never, enabled.ValueGenerated);
        Assert.True(model.FindProperty(nameof(User.AnalyticsPreferenceUpdatedAtUtc))!.IsConcurrencyToken);
    }
}
