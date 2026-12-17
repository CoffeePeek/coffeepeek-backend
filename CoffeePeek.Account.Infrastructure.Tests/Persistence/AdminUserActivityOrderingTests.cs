using AdminUserActivityCounts = CoffeePeek.Account.Domain.Entities.UserAggregate.AdminUserActivityCounts;
using CoffeePeek.Account.Domain.Entities.RoleAggregate;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Account.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Infrastructure.Tests.Persistence;

public sealed class AdminUserActivityOrderingTests
{
    [Theory]
    [InlineData("homeCheckIns", "asc")]
    [InlineData("homeCheckIns", "desc")]
    [InlineData("shopCheckIns", "asc")]
    [InlineData("shopCheckIns", "desc")]
    [InlineData("addedShops", "desc")]
    [InlineData("addedRoasters", "desc")]
    [InlineData("edits", "desc")]
    public async Task SortsAllUsersBeforePaging_WithZeroUsersAndStableTies(string metric, string direction)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new AccountDbContext(new DbContextOptionsBuilder<AccountDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var role = Role.Create("User");
        var users = Enumerable.Range(0, 47).Select(i => User.Register($"u{i}@example.com", $"user{i:D2}", "test-hash", role)).ToArray();
        db.Users.AddRange(users); await db.SaveChangesAsync(ct);
        var counts = users.Take(26).Select((u, i) => (u.Id, Count: i % 4 + 1)).ToDictionary(x => x.Id,
            x => new AdminUserActivityCounts(x.Count, x.Count, x.Count, x.Count, x.Count));
        var ordering = new AdminUserActivityOrdering(metric, direction, counts);
        var repository = new AdminUserQueryRepository(db);
        var actual = new List<Guid>();
        for (var page = 1; page <= 5; page++)
        {
            var (items, total) = await repository.GetUsersAsync(page, 10, null, "User", null, ct, ordering);
            Assert.Equal(47, total); actual.AddRange(items.Select(x => x.User.Id));
        }
        var values = users.Select(u => (u.Id, Count: counts.GetValueOrDefault(u.Id)?.Value(metric) ?? 0));
        var expected = direction == "asc" ? values.OrderBy(x => x.Count).ThenBy(x => x.Id) : values.OrderByDescending(x => x.Count).ThenBy(x => x.Id);
        Assert.Equal(expected.Select(x => x.Id), actual);
        var filtered = await repository.GetUsersAsync(1, 100, null, "Admin", null, ct, ordering);
        Assert.Empty(filtered.Items); Assert.Equal(0, filtered.TotalCount);
    }

    [Fact]
    public void PostgresUsesParameterizedArrayOrderingBeforeLimit()
    {
        using var db = new AccountDbContext(new DbContextOptionsBuilder<AccountDbContext>()
            .UseNpgsql("Host=localhost;Database=model_only;Username=model_only;Password=model_only").Options);
        var counts = new Dictionary<Guid, AdminUserActivityCounts> { [Guid.NewGuid()] = new(ShopCheckIns: 3) };
        var query = new AdminUserQueryRepository(db).BuildUsersQuery("abc_%", "User");
        var sql = AdminUserQueryRepository.ApplyOrdering(query, new("shopCheckIns", "desc", counts)).Skip(20).Take(20).ToQueryString();
        Assert.Contains("array_position", sql); Assert.Contains("ANY", sql); Assert.Contains("LIMIT", sql); Assert.Contains("OFFSET", sql);
        Assert.Contains("strpos", sql); Assert.Contains("EXISTS", sql);
    }
}
