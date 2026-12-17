using CoffeePeek.Testing;
using CoffeePeek.Account.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CoffeePeek.Account.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class UsernameSelectionRepairMigrationTests : IClassFixture<UsernameSelectionRepairDatabase>
{
    private readonly UsernameSelectionRepairDatabase database;
    public UsernameSelectionRepairMigrationTests(UsernameSelectionRepairDatabase database)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.database = database;
    }

    [Fact]
    public async Task RepairReleasesLegacyAccountsAndKeepsNewRegistrationsPending()
    {
        await using var db = database.Context();
        var rows = await db.Users.ToDictionaryAsync(u => u.Username.Value, TestContext.Current.CancellationToken);
        Assert.False(rows["LegacyGoogle"].UsernameSelectionRequired);
        Assert.False(rows["LegacyApple"].UsernameSelectionRequired);
        Assert.False(rows["LateLegacyGoogle"].UsernameSelectionRequired);
        Assert.False(rows["LateLegacyApple"].UsernameSelectionRequired);
        Assert.True(rows["NewGoogle"].UsernameSelectionRequired);
        Assert.True(rows["NewApple"].UsernameSelectionRequired);
        Assert.True(rows["BoundaryGoogle"].UsernameSelectionRequired);
        Assert.All(rows.Values, user =>
        {
            Assert.Null(user.PublicSlug);
            Assert.Null(user.UsernameChangedAtUtc);
            Assert.Empty(user.UsernameChangeHistoryUtc);
        });
        foreach (var operation in new KeepUsernameSelectionForNewRegistrations().UpOperations.OfType<SqlOperation>())
            await db.Database.ExecuteSqlRawAsync(operation.Sql, TestContext.Current.CancellationToken);
        var retried = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Username.Value, TestContext.Current.CancellationToken);
        Assert.All(rows, row => Assert.Equal(row.Value.UsernameSelectionRequired, retried[row.Key].UsernameSelectionRequired));
    }
}
