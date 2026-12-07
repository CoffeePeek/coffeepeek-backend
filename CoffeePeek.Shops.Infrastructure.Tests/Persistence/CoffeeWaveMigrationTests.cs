using System.Text.Json;
using System.Text.RegularExpressions;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace CoffeePeek.Shops.Infrastructure.Tests.Persistence;
public sealed class CoffeeWaveMigrationTests
{
    [Fact]
    public void MigrationUsesOnly248ApprovedUniqueSlugsAndNeverOverwritesManualClassification()
    {
        using var source = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "approved-coffee-waves-2026-12-07.json")));
        var assignments = source.RootElement.GetProperty("assignments").EnumerateArray().ToArray();
        Assert.Equal(248, assignments.Length);
        Assert.Equal(130, source.RootElement.GetProperty("unassignedRows").GetInt32());
        Assert.Equal(248, assignments.Select(x => x.GetProperty("slug").GetString()).Distinct().Count());
        Assert.Equal(68, assignments.Count(x => x.GetProperty("coffeeWave").GetInt32() == 2));
        Assert.Equal(180, assignments.Count(x => x.GetProperty("coffeeWave").GetInt32() == 3));
        Assert.All(assignments, x => Assert.InRange(x.GetProperty("coffeeWave").GetInt32(), 1, 4));
        using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>()
            .UseNpgsql("Host=localhost;Port=1;Database=model_only;Username=model_only;Password=model_only").Options);
        var migration = db.Database.GetMigrations().Single(m => m.EndsWith("_AddCoffeeWave"));
        var previous = db.Database.GetMigrations().TakeWhile(id => id != migration).Last();
        var sql = db.GetService<IMigrator>().GenerateScript(previous, migration);
        Assert.Contains("\"CoffeeWave\" BETWEEN 1 AND 4", sql);
        Assert.Contains("s.\"CoffeeWave\" IS NULL", sql);
        var slugColumn = db.Model.FindEntityType(typeof(CoffeeShop))!
            .FindProperty(nameof(CoffeeShop.PublicSlug))!.GetColumnName();
        Assert.Equal("Slug", slugColumn);
        Assert.Contains($"s.\"{slugColumn}\" = approved.slug", sql);
        Assert.DoesNotContain("s.\"PublicSlug\"", sql);
        Assert.Contains("s.\"ProfileRevision\" + 1", sql);
        foreach (var row in assignments)
            Assert.Contains("('" + row.GetProperty("slug").GetString() + "', " + row.GetProperty("coffeeWave").GetInt32() + ")", sql);
        Assert.Equal(248, Regex.Matches(sql, @"\('[a-z0-9-]+', [1-4]\)").Count);
        Assert.DoesNotContain("INSERT INTO \"Shops\"", sql);
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
