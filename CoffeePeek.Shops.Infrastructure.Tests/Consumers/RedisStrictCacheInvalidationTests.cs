using CoffeePeek.Shared.Domain.Interfaces.Infrastructure;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Persistence.Cache.Redis;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using StackExchange.Redis;

namespace CoffeePeek.Shops.Infrastructure.Tests.Consumers;

public class RedisStrictCacheInvalidationTests
{
    [Fact]
    public async Task StrictDelete_PropagatesRedisFailure()
    {
        var database = new Mock<IDatabase>();
        database.Setup(d => d.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .ThrowsAsync(new RedisConnectionException(ConnectionFailureType.UnableToConnect, "unavailable"));
        var multiplexer = new Mock<IConnectionMultiplexer>();
        multiplexer.Setup(m => m.GetDatabase(It.IsAny<int>(), It.IsAny<object?>()))
            .Returns(database.Object);

        var cache = new RedisService(multiplexer.Object, NullLogger<RedisService>.Instance);
        var action = () => ((IStrictCacheInvalidator)cache).RemoveAsync(
            CacheKey.Shop.PublicPlatformStats(), TestContext.Current.CancellationToken);

        await action.Should().ThrowAsync<RedisConnectionException>();
    }

    [Fact]
    public async Task StrictPatternDelete_WithoutServer_PropagatesFailure()
    {
        var multiplexer = new Mock<IConnectionMultiplexer>();
        multiplexer.Setup(m => m.GetDatabase(It.IsAny<int>(), It.IsAny<object?>()))
            .Returns(Mock.Of<IDatabase>());
        var cache = new RedisService(multiplexer.Object, NullLogger<RedisService>.Instance);

        var action = () => ((IStrictCacheInvalidator)cache).RemoveByPatternAsync(
            CacheKey.Shop.SearchPattern(), TestContext.Current.CancellationToken);

        await action.Should().ThrowAsync<RedisConnectionException>();
    }

    [Fact]
    public async Task AdminOperations_ReportAnUnavailableCacheInsteadOfAnEmptyResult()
    {
        var failure = new RedisConnectionException(ConnectionFailureType.UnableToConnect, "unavailable");
        var database = new Mock<IDatabase>();
        database.Setup(d => d.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>())).ThrowsAsync(failure);
        var (cache, server) = WithServer(database);
        server.Setup(s => s.KeysAsync(It.IsAny<int>(), It.IsAny<RedisValue>(), It.IsAny<int>(), It.IsAny<long>(), It.IsAny<int>(), It.IsAny<CommandFlags>()))
            .Throws(failure);
        IAdminCacheService admin = cache;
        var ct = TestContext.Current.CancellationToken;

        foreach (var action in new Func<Task>[]
        {
            () => admin.RemoveAsync(new CacheKey("shop:1"), ct),
            () => admin.RemoveByPatternAsync("shop:*", ct),
            () => admin.GetKeysAsync("shop:*", 10, ct)
        })
            (await action.Should().ThrowAsync<ServiceUnavailableException>()).Which.StatusCode.Should().Be(503);
        // Ordinary cache use stays soft.
        await cache.RemoveAsync(new CacheKey("shop:1"));
        (await cache.RemoveByPattern("shop:*", ct)).Should().Be(0);
    }

    [Fact]
    public async Task AdminDelete_OfAMissingKeySucceeds()
    {
        var (cache, _) = WithServer(new Mock<IDatabase>());
        await ((IAdminCacheService)cache).RemoveAsync(new CacheKey("shop:absent"), TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(3, 2)]
    [InlineData(0, 0)]
    public async Task PatternDelete_ReportsWhatWasDeletedRatherThanFound(int found, int deleted)
    {
        var database = new Mock<IDatabase>();
        database.Setup(d => d.KeyDeleteAsync(It.Is<RedisKey[]>(k => k.Length == found), It.IsAny<CommandFlags>())).ReturnsAsync(deleted);
        var (cache, server) = WithServer(database);
        server.Setup(s => s.KeysAsync(It.IsAny<int>(), It.IsAny<RedisValue>(), It.IsAny<int>(), It.IsAny<long>(), It.IsAny<int>(), It.IsAny<CommandFlags>()))
            .Returns(() => Enumerable.Range(0, found).Select(i => (RedisKey)$"shop:{i}").ToAsyncEnumerable());
        var ct = TestContext.Current.CancellationToken;

        (await cache.RemoveByPattern("shop:*", ct)).Should().Be(deleted);
        (await ((IStrictCacheInvalidator)cache).RemoveByPatternAsync("shop:*", ct)).Should().Be(deleted);
        (await ((IAdminCacheService)cache).RemoveByPatternAsync("shop:*", ct)).Should().Be(deleted);
    }

    private static (RedisService Cache, Mock<IServer> Server) WithServer(Mock<IDatabase> database)
    {
        var endpoint = new System.Net.DnsEndPoint("redis", 6379);
        var server = new Mock<IServer>();
        var multiplexer = new Mock<IConnectionMultiplexer>();
        multiplexer.Setup(m => m.GetDatabase(It.IsAny<int>(), It.IsAny<object?>())).Returns(database.Object);
        multiplexer.Setup(m => m.GetEndPoints(It.IsAny<bool>())).Returns([endpoint]);
        multiplexer.Setup(m => m.GetServer(endpoint, It.IsAny<object?>())).Returns(server.Object);
        return (new RedisService(multiplexer.Object, NullLogger<RedisService>.Instance), server);
    }
}
