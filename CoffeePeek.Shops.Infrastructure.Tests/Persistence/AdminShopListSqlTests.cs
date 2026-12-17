using System.Linq.Expressions;
using System.Reflection;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shops.Persistance.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.Persistence;

public sealed class AdminShopListSqlTests
{
    [Theory]
    [InlineData("name")]
    [InlineData("coffeeFocus")]
    [InlineData("dataCompletenessScore")]
    [InlineData("status")]
    [InlineData("createdAtUtc")]
    [InlineData("rating")]
    [InlineData("distance")]
    public void RichFiltersAndEverySort_TranslateToPostgresBeforePagination(string sortBy)
    {
        using var db = new ShopsDbContext(new DbContextOptionsBuilder<ShopsDbContext>()
            .UseNpgsql("Host=unused;Database=unused;Username=unused").Options);
        var repo = new AdminCoffeeShopQueryRepository(db);
        var filters = new AdminCoffeeShopListOptions {
            CityId = Guid.NewGuid(), Type = CoffeeFocusType.Specialty, PriceRange = PriceRange.Cheap,
            EquipmentIds = [Guid.NewGuid()], BeanIds = [Guid.NewGuid()], RoasterIds = [Guid.NewGuid()],
            BrewMethodIds = [Guid.NewGuid()], TagIds = [Guid.NewGuid()], IsOpen = true, IsNew = true,
            HasPhotos = true, IsHidden = false, MinCompleteness = 30, MinRating = 4,
            FavoritesOnly = true, VisitedOnly = true, ViewerUserId = Guid.NewGuid(),
            Latitude = 53.9m, Longitude = 27.56m, RadiusKm = 3, SortBy = sortBy, SortDirection = "desc"
        };
        // Npgsql query compilation catches unsupported joins and geo math that InMemory cannot.
        var type = typeof(AdminCoffeeShopQueryRepository);
        var instance = BindingFlags.Instance | BindingFlags.NonPublic;
        var query = type.GetMethod("FilterShops", instance)!.Invoke(repo, [db.Shops.AsNoTracking(), filters]);
        var hits = (IQueryable)type.GetMethod("WithMetrics", instance)!.Invoke(repo, [query, filters])!;
        var row = Expression.Parameter(hits.ElementType, "hit");
        var match = Expression.AndAlso(
            Expression.GreaterThanOrEqual(Expression.Property(row, "Rating"), Expression.Constant(4m)),
            Expression.LessThanOrEqual(Expression.Property(row, "Distance"), Expression.Constant((double?)3000, typeof(double?))));
        hits = hits.Provider.CreateQuery(Expression.Call(typeof(Queryable), "Where", [hits.ElementType],
            hits.Expression, Expression.Quote(Expression.Lambda(match, row))));
        var ordered = (IQueryable)type.GetMethod("SortShops", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [hits, filters])!;
        var page = ordered.Provider.CreateQuery(Expression.Call(typeof(Queryable), "Take", [hits.ElementType],
            Expression.Call(typeof(Queryable), "Skip", [hits.ElementType], ordered.Expression, Expression.Constant(20)), Expression.Constant(20)));
        var sql = page.ToQueryString();
        Assert.Contains("ORDER BY", sql);
        Assert.Contains("LIMIT", sql);
        Assert.Contains("OFFSET", sql);
        Assert.Contains("asin(", sql);
        Assert.Contains("DiscoveryFavorites", sql);
        Assert.Contains("SavedCollections", sql);
        Assert.Contains("IsNew", sql);
        Assert.Contains("CheckIns", sql);
    }
}
