using CoffeePeek.Account.Domain.Entities;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Account.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Infrastructure.Tests.Persistence;

public sealed class RefreshTokenConcurrencyTests
{
    [Fact]
    public async Task StaleRotation_CannotConsumeTheSameTokenTwice()
    {
        var options = new DbContextOptionsBuilder<AccountDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var ct = TestContext.Current.CancellationToken;
        await using var first = new AccountDbContext(options);
        var user = User.CreateExternal("race@example.com", "Google", "subject");
        user.AddSession("old", TimeSpan.FromDays(7), "browser", "ip");
        first.Users.Add(user);
        await first.SaveChangesAsync(ct);
        await using var second = new AccountDbContext(options);
        var stale = await second.Users.Include(u => u.RefreshTokens).SingleAsync(ct);

        user.RotateRefreshToken("old", "winner", TimeSpan.FromDays(7), "browser", "ip");
        stale.RotateRefreshToken("old", "loser", TimeSpan.FromDays(7), "browser", "ip");
        await first.SaveChangesAsync(ct);

        var save = () => second.SaveChangesAsync(ct);
        await save.Should().ThrowAsync<DbUpdateConcurrencyException>();
    }

    [Fact]
    public void PostgresModel_RequiresOriginalRevocationStateForUpdates()
    {
        using var db = new AccountDbContext(new DbContextOptionsBuilder<AccountDbContext>()
            .UseNpgsql("Host=localhost;Database=unused;Username=unused").Options);
        var entity = db.Model.FindEntityType(typeof(RefreshToken))!;
        entity.FindProperty(nameof(RefreshToken.IsRevoked))!.IsConcurrencyToken.Should().BeTrue();
        entity.FindProperty(nameof(RefreshToken.ReplacedByTokenId))!.IsNullable.Should().BeTrue();
        entity.FindProperty(nameof(RefreshToken.RotatedAtUtc))!.IsNullable.Should().BeTrue();
    }

    [Fact]
    public async Task ReloadedRotation_PreservesReplacementAndReplayExpiry()
    {
        var options = new DbContextOptionsBuilder<AccountDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var ct = TestContext.Current.CancellationToken;
        var now = DateTime.UtcNow;
        Guid replacementId;
        DateTime expiry;
        await using (var db = new AccountDbContext(options))
        {
            var user = User.CreateExternal("reload@example.com", "Google", "subject");
            user.AddSession("old", TimeSpan.FromDays(7), "browser", "ip");
            db.Users.Add(user);
            await db.SaveChangesAsync(ct);
            var rotation = user.RotateRefreshToken("old", "replacement", TimeSpan.FromDays(7), "browser", "ip", now);
            replacementId = rotation.Token!.Id;
            expiry = rotation.Token.ExpiryDate;
            await db.SaveChangesAsync(ct);
        }

        await using var retryDb = new AccountDbContext(options);
        var reloaded = (await new UserRepository(retryDb).GetByRefreshToken("old", ct))!;
        var replay = reloaded.RotateRefreshToken("old", "unused", TimeSpan.FromDays(7), "browser", "ip", now.AddSeconds(2));

        replay.Status.Should().Be(RefreshTokenRotationStatus.Replayed);
        replay.Token!.Id.Should().Be(replacementId);
        replay.Token.ExpiryDate.Should().Be(expiry);
        await retryDb.SaveChangesAsync(ct);
        (await retryDb.RefreshTokens.CountAsync(ct)).Should().Be(2);
    }
}
