using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Moderation.Domain.Aggregates.ModerationReviewAggregate;
using CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeeShop.Moderation.Persistence.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CoffeePeek.Account.Infrastructure.Tests.Persistence;

public sealed class RetiredActivitySchemaTests
{
    private const string ModelOnly = "Host=localhost;Port=1;Database=model_only;Username=model_only;Password=model_only";

    [Fact]
    public void RuntimeModelsRetireLocationProofAndScoresWithoutDeletingHistoricalSchema()
    {
        using var account = new AccountDbContext(new DbContextOptionsBuilder<AccountDbContext>().UseNpgsql(ModelOnly).Options);
        using var shops = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>().UseNpgsql(ModelOnly).Options);
        using var moderation = new ModerationDbContext(new DbContextOptionsBuilder<ModerationDbContext>().UseNpgsql(ModelOnly).Options);

        Assert.DoesNotContain(account.Model.GetEntityTypes(), entity => entity.GetTableName() == "ActivityScores");
        var checkIn = shops.Model.FindEntityType(typeof(CheckIn))!;
        foreach (var name in new[] { "DeviceLatitude", "DeviceLongitude", "LocationAccuracyMeters", "LeaderboardOverride", "LeaderboardVersion" })
            Assert.Null(checkIn.FindProperty(name));
        var review = moderation.Model.FindEntityType(typeof(ModerationReview))!;
        foreach (var name in new[] { "LeaderboardGeoStatus", "LeaderboardOverride", "LeaderboardReason", "ShopDistanceMeters" })
            Assert.Null(review.FindProperty(name));

        CheckMigration(account, "RetireActivityLeaderboard");
        CheckMigration(shops, "RetireCheckInLocationAndLeaderboard");
        CheckMigration(moderation, "RetireCheckInLeaderboardDecisions");
    }

    private static void CheckMigration(DbContext context, string name)
    {
        var assembly = context.GetService<IMigrationsAssembly>();
        var type = assembly.Migrations.Values.Single(type => type.Name == name);
        var migration = (Migration)Activator.CreateInstance(type.AsType())!;
        Assert.Empty(migration.UpOperations);
        Assert.Empty(migration.DownOperations);
        Assert.False(context.Database.HasPendingModelChanges());
    }
}
