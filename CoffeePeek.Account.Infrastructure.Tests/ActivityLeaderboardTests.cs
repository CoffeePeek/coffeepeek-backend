using System.Net;
using System.Text.Json;
using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Application.Features.Admin.Users;
using CoffeePeek.Account.Domain.Entities.RoleAggregate;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Account.Persistence.Profiles;
using CoffeePeek.Account.Persistence.Repositories;
using CoffeePeek.AccountService.Controllers;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shared.Web.Handlers;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

using AdminUserActivityCounts = CoffeePeek.Account.Domain.Entities.UserAggregate.AdminUserActivityCounts;

namespace CoffeePeek.Account.Infrastructure.Tests;

public sealed class ActivityLeaderboardTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly AccountDbContext db = new(new DbContextOptionsBuilder<AccountDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Role role = Role.Create("User");
    private readonly Dictionary<Guid, AdminUserActivityCounts> counts = [];
    private readonly Mock<IAdminUserActivityClient> activity = new();
    private readonly Mock<IUserBlockStore> blocks = new();
    private readonly List<Guid> roasterIds = [];

    public ActivityLeaderboardTests()
    {
        activity.Setup(a => a.GetPublicAsync(It.IsAny<AdminUserActivityPeriod>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new AdminUserActivitySnapshot(counts, roasterIds.ToArray()));
        blocks.Setup(b => b.ExcludedUserIdsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
    }

    [Fact]
    public async Task EveryActionCountsOnce_AndEqualNumbersShareAPlace()
    {
        var mixed = Person("mixed", "Минск", new(1, 2, 1, 0, 1));
        Roaster(mixed);
        Person("bean", "Гродно", new(ShopCheckIns: 6));
        var third = Person("third", "Минск", new(Edits: 2));
        Person("idle", "Минск", new());
        await db.SaveChangesAsync(Ct);

        var board = await Reader().ReadAsync("month", null, third, Ct);

        board.Items.Select(i => (i.Rank, i.UserName, i.Actions, i.CheckIns, i.Additions, i.Edits))
            .Should().Equal((1, "bean", 6, 6, 0, 0), (1, "mixed", 6, 3, 2, 1), (3, "third", 2, 0, 0, 2));
        board.TotalCount.Should().Be(3);
        board.Me.Should().BeSameAs(board.Items[2]);
        board.Items[1].Address.CanonicalPath.Should().Be("/users/mixed");
        (board.Period, board.StartsAtUtc).Should().Be(("month", DateTime.Parse("2026-12-31T21:00:00Z").ToUniversalTime()));
    }

    [Fact]
    public async Task CityIgnoresLetterCase_AndClosedAccountsTakeNoPlace()
    {
        var closed = Person("closed", "Минск", new(ShopCheckIns: 9));
        var banned = Person("banned", "Минск", new(ShopCheckIns: 8));
        Person("other", "Гродно", new(ShopCheckIns: 7));
        Person("nowhere", null, new(ShopCheckIns: 6));
        var first = Person("first", " МИНСК ", new(ShopCheckIns: 2));
        var second = Person("second", "Минск", new(ShopCheckIns: 1));
        db.Users.Local.Single(u => u.Id == closed).SetSoftDelete();
        db.Users.Local.Single(u => u.Id == banned).SetBlocked(true);
        await db.SaveChangesAsync(Ct);

        var board = await Reader().ReadAsync("all", "минск ", null, Ct);

        board.Items.Select(i => (i.Rank, i.UserName)).Should().Equal((1, "first"), (2, "second"));
        board.Me.Should().BeNull();
        (await Reader().ReadCityRankAsync(second, "Минск", Ct)).Should().Be(2);
        (await Reader().ReadCityRankAsync(first, null, Ct)).Should().BeNull();
        (await Reader().ReadCityRankAsync(closed, "Минск", Ct)).Should().BeNull();
    }

    [Fact]
    public async Task ListStopsAtOneHundred_KeepsTheViewersRow_AndHidesBlockedPeopleWithoutMovingPlaces()
    {
        var people = Enumerable.Range(1, 103).Select(i => Person($"user{i}", null, new(ShopCheckIns: 200 - i))).ToArray();
        await db.SaveChangesAsync(Ct);
        blocks.Setup(b => b.ExcludedUserIdsAsync(people[102], It.IsAny<CancellationToken>())).ReturnsAsync([people[0]]);

        var board = await Reader().ReadAsync("week", null, people[102], Ct);

        board.Items.Should().HaveCount(100);
        board.Items.Select(i => i.Rank).Should().Equal(Enumerable.Range(2, 100));
        board.Me!.Rank.Should().Be(103);
        board.TotalCount.Should().Be(103);
    }

    [Fact]
    public async Task CountsAreReusedForAMinute_ButFailuresAreNot()
    {
        var user = Person("reader", "Минск", new(Edits: 1));
        await db.SaveChangesAsync(Ct);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        activity.SetupSequence(a => a.GetPublicAsync(It.IsAny<AdminUserActivityPeriod>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ServiceUnavailableException("down")).ReturnsAsync(new AdminUserActivitySnapshot(counts, []));

        await Assert.ThrowsAsync<ServiceUnavailableException>(() => Reader(cache).ReadCityRankAsync(user, "Минск", Ct));
        (await Reader(cache).ReadCityRankAsync(user, "Минск", Ct)).Should().Be(1);
        (await Reader(cache).ReadAsync("month", null, null, Ct)).TotalCount.Should().Be(1);

        activity.Verify(a => a.GetPublicAsync(It.IsAny<AdminUserActivityPeriod>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Theory]
    [InlineData("", HttpStatusCode.OK)]
    [InlineData("?period=week&city=%D0%9C%D0%B8%D0%BD%D1%81%D0%BA", HttpStatusCode.OK)]
    [InlineData("?period=year", HttpStatusCode.BadRequest)]
    [InlineData("?period=all", HttpStatusCode.ServiceUnavailable)]
    public async Task GuestsReadTheListOverHttp(string query, HttpStatusCode expected)
    {
        Person("anna", "Минск", new(ShopCheckIns: 1));
        await db.SaveChangesAsync(Ct);
        activity.Setup(a => a.GetPublicAsync(It.Is<AdminUserActivityPeriod>(p => p.Period == "all"), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ServiceUnavailableException("down"));
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            { EnvironmentName = "Testing", ApplicationName = typeof(ActivityLeaderboardController).Assembly.FullName });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton<IActivityLeaderboardReader>(Reader()).AddSingleton(Mock.Of<IUserContext>());
        builder.Services.AddExceptionHandler<GlobalExceptionHandler>().AddProblemDetails();
        builder.Services.AddAuthorization();
        builder.Services.AddControllers().AddApplicationPart(typeof(ActivityLeaderboardController).Assembly);
        await using var app = builder.Build();
        app.UseExceptionHandler();
        app.MapControllers();
        await app.StartAsync(Ct);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        using var response = await client.GetAsync("/api/v1/activity-leaderboard" + query, Ct);

        response.StatusCode.Should().Be(expected);
        if (expected != HttpStatusCode.OK) return;
        var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement;
        json.EnumerateObject().Select(p => p.Name).Should().Equal("period", "startsAtUtc", "endsAtUtc", "totalCount", "items", "me");
        json.GetProperty("period").GetString().Should().Be(query.Length == 0 ? "month" : "week");
        json.GetProperty("items")[0].EnumerateObject().Select(p => p.Name)
            .Should().Equal("rank", "userName", "avatarUrl", "address", "actions", "checkIns", "additions", "edits");
        json.GetProperty("me").ValueKind.Should().Be(JsonValueKind.Null);
    }

    private ActivityLeaderboardReader Reader(IMemoryCache? cache = null)
    {
        var time = new Mock<TimeProvider>();
        time.Setup(t => t.GetUtcNow()).Returns(DateTimeOffset.Parse("2027-01-02T10:00:00Z"));
        return new(db, activity.Object, new AdminUserQueryRepository(db), blocks.Object, cache ?? new MemoryCache(new MemoryCacheOptions()),
            Microsoft.Extensions.Options.Options.Create(new MediaPublicUrlOptions()), time.Object);
    }

    private Guid Person(string name, string? city, AdminUserActivityCounts actions)
    {
        var user = User.Register(name + "@example.com", name, "hash", role);
        user.SetPublicSlug(name);
        user.UpdateDetails(city, null, null, null);
        db.Users.Add(user);
        counts[user.Id] = actions;
        return user.Id;
    }

    private void Roaster(Guid author)
    {
        roasterIds.Add(Guid.NewGuid());
        db.UserRoasterCredits.Add(new UserRoasterCredit(roasterIds[^1], author));
    }
}
