using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Infrastructure.Tests.Persistence;

public sealed class UsernameSelectionPersistenceTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConcurrentChoicesCannotOverwriteCommittedSelection(bool sameFirstChoice)
    {
        var options = new DbContextOptionsBuilder<AccountDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var seed = new AccountDbContext(options);
        var user = User.CreateExternal("generated@example.com", "GoogleProvider", "subject");
        seed.Users.Add(user);
        await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        await using var first = new AccountDbContext(options);
        await using var stale = new AccountDbContext(options);
        var left = await first.Users.SingleAsync(TestContext.Current.CancellationToken);
        var right = await stale.Users.SingleAsync(TestContext.Current.CancellationToken);
        left.SelectUsername(Username.Create(sameFirstChoice ? "generated" : "Chosen"));
        right.SelectUsername(Username.Create("Other"));
        await first.SaveChangesAsync(TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => stale.SaveChangesAsync(TestContext.Current.CancellationToken));

        await using var verify = new AccountDbContext(options);
        var actual = await verify.Users.SingleAsync(TestContext.Current.CancellationToken);
        Assert.False(actual.UsernameSelectionRequired);
        Assert.Equal(left.Username, actual.Username);
        Assert.Empty(actual.UsernameChangeHistoryUtc);
    }

    [Fact]
    public void ModelKeepsSetupAndRenameConcurrencyIndependent()
    {
        using var db = new AccountDbContext(new DbContextOptionsBuilder<AccountDbContext>()
            .UseNpgsql("Host=localhost;Database=unused;Username=unused").Options);
        var entity = db.Model.FindEntityType(typeof(User))!;
        Assert.True(entity.FindProperty(nameof(User.UsernameSelectionRequired))!.IsConcurrencyToken);
        Assert.False((bool)entity.FindProperty(nameof(User.UsernameSelectionRequired))!.GetDefaultValue()!);
        Assert.True(entity.FindProperty(nameof(User.UsernameChangeHistoryUtc))!.IsConcurrencyToken);
    }
}
