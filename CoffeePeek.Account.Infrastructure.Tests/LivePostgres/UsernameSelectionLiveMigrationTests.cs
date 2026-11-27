using CoffeePeek.Testing;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class UsernameSelectionLiveMigrationTests : IClassFixture<UsernameSelectionMigrationDatabase>
{
    private readonly UsernameSelectionMigrationDatabase database;
    public UsernameSelectionLiveMigrationTests(UsernameSelectionMigrationDatabase database)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.database = database;
    }

    [Fact]
    public async Task UpgradeRequiresOnlyUnconfirmedOAuthNamesWithoutRenamingAnyUser()
    {
        await using var db = database.Context();
        var rows = await db.Users.ToDictionaryAsync(u => u.Username.Value, TestContext.Current.CancellationToken);
        Assert.True(rows["LegacyGoogle"].UsernameSelectionRequired);
        Assert.True(rows["LegacyApple"].UsernameSelectionRequired);
        Assert.False(rows["ManualOAuth"].UsernameSelectionRequired);
        Assert.False(rows["PasswordLinked"].UsernameSelectionRequired);
        Assert.False(rows["Basic"].UsernameSelectionRequired);
        Assert.All(rows.Values, user => Assert.Null(user.PublicSlug));
        Assert.Single(rows["ManualOAuth"].UsernameChangeHistoryUtc);
    }
}
