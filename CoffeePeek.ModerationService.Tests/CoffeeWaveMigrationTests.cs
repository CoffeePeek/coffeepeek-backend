using CoffeePeek.Moderation.Domain.Aggregates;
using CoffeeShop.Moderation.Persistence.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace CoffeePeek.ModerationService.Tests;
public sealed class CoffeeWaveMigrationTests
{
    [Fact]
    public void ModerationMigrationAddsOnlyNullableConstrainedWave_AndMatchesModel()
    {
        using var db = new ModerationDbContext(new DbContextOptionsBuilder<ModerationDbContext>()
            .UseNpgsql("Host=localhost;Port=1;Database=model_only;Username=model_only;Password=model_only").Options);
        var migration = db.Database.GetMigrations().Single(m => m.EndsWith("_AddModerationCoffeeWave"));
        var previous = db.Database.GetMigrations().TakeWhile(m => m != migration).Last();
        var sql = db.GetService<IMigrator>().GenerateScript(previous, migration);
        Assert.Contains("ADD \"CoffeeWave\" integer", sql);
        Assert.Contains("\"CoffeeWave\" BETWEEN 1 AND 4", sql);
        Assert.DoesNotContain("ADD \"xmin\"", sql);
        Assert.True(db.Model.FindEntityType(typeof(ModerationShop))!.FindProperty("CoffeeWave")!.IsNullable);
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
