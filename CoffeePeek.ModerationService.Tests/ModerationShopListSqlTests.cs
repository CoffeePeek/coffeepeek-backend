using System.Linq.Expressions;
using System.Reflection;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeeShop.Moderation.Persistence.Configuration;
using CoffeeShop.Moderation.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.ModerationService.Tests;

public sealed class ModerationShopListSqlTests
{
    [Theory]
    [InlineData("name")]
    [InlineData("address")]
    [InlineData("description")]
    [InlineData("dataCompletenessScore")]
    [InlineData("status")]
    [InlineData("createdAtUtc")]
    [InlineData("distance")]
    public void EverySortAndRichFilters_TranslateToPostgresWithoutClientEvaluation(string sortBy)
    {
        using var db = new ModerationDbContext(new DbContextOptionsBuilder<ModerationDbContext>()
            .UseNpgsql("Host=unused;Database=unused;Username=unused")
            .Options);
        var options = new ModerationShopListOptions
        {
            CityId = Guid.NewGuid(), EquipmentIds = [Guid.NewGuid()], BeanIds = [Guid.NewGuid()],
            RoasterIds = [Guid.NewGuid()], BrewMethodIds = [Guid.NewGuid()], HasPhotos = true,
            IsNew = true, IsOpen = true, Latitude = 53.9m, Longitude = 27.5m,
            SortBy = sortBy, SortDirection = "desc", MinCompleteness = 15, RadiusKm = 3
        };
        // Inspect the actual repository query with Npgsql: InMemory would not detect missing
        // SQL translation for JSON menu collections, geo math or nested collection predicates.
        var flags = BindingFlags.Static | BindingFlags.NonPublic;
        var type = typeof(QueryModerationShopRepository);
        var shops = type.GetMethod("FilterShops", flags)!.Invoke(null, [db.ModerationShops.AsNoTracking(), options, DateTime.UtcNow]);
        var rows = (IQueryable)type.GetMethod("ProjectRows", flags)!.Invoke(null, [shops, options])!;
        var row = Expression.Parameter(rows.ElementType, "row");
        var completeness = Expression.GreaterThanOrEqual(Expression.Property(row, "Completeness"), Expression.Constant(15));
        rows = rows.Provider.CreateQuery(Expression.Call(typeof(Queryable), "Where", [rows.ElementType],
            rows.Expression, Expression.Quote(Expression.Lambda(completeness, row))));
        var ordered = (IQueryable)type.GetMethod("OrderRows", flags)!.Invoke(null, [rows, options])!;
        var page = ordered.Provider.CreateQuery(Expression.Call(typeof(Queryable), "Take", [rows.ElementType],
            Expression.Call(typeof(Queryable), "Skip", [rows.ElementType], ordered.Expression, Expression.Constant(20)), Expression.Constant(20)));
        var sql = page.ToQueryString();
        Assert.Contains("ORDER BY", sql);
        Assert.Contains("LIMIT", sql);
        Assert.Contains("OFFSET", sql);
        Assert.Contains("Menu", sql);
    }
}
