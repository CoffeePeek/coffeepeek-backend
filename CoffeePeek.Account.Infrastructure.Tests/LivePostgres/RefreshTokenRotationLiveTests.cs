using CoffeePeek.Account.Domain.Entities;
using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Application.Features.Auth.RefreshToken;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Account.Persistence.Repositories;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Persistence.Data;
using CoffeePeek.Testing;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MsOptions = Microsoft.Extensions.Options.Options;
using Moq;

namespace CoffeePeek.Account.Infrastructure.Tests.LivePostgres;

[Trait("Category", LivePostgresServer.Category)]
public sealed class RefreshTokenRotationLiveTests : IClassFixture<AccountLiveDatabase>
{
    private readonly AccountLiveDatabase fixture;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public RefreshTokenRotationLiveTests(AccountLiveDatabase fixture)
    {
        Assert.SkipUnless(LivePostgresServer.IsConfigured, LivePostgresServer.SkipReason);
        this.fixture = fixture;
    }

    private async Task<string> SeedAsync()
    {
        var id = await fixture.RegisterAsync("Refresh" + Guid.NewGuid().ToString("N")[..12], false, Ct);
        await using var db = fixture.Context(false);
        var user = await db.Users.SingleAsync(u => u.Id == id, Ct);
        var token = Guid.NewGuid().ToString("N");
        user.AddSession(token, TimeSpan.FromDays(7), "browser", "ip");
        user.AddSession(token + "-other", TimeSpan.FromDays(7), "mobile", "other-ip");
        await db.SaveChangesAsync(Ct);
        return token;
    }

    [Fact]
    public async Task CompetingRotations_RollBackLoserAndRetryReturnsCommittedToken()
    {
        var old = await SeedAsync();
        await using var first = fixture.Context(false);
        await using var second = fixture.Context(false);
        await using var firstTransaction = await first.Database.BeginTransactionAsync(Ct);
        await using var secondTransaction = await second.Database.BeginTransactionAsync(Ct);
        var a = (await new UserRepository(first).GetByRefreshToken(old, Ct))!;
        var b = (await new UserRepository(second).GetByRefreshToken(old, Ct))!;
        var winner = a.RotateRefreshToken(old, old + "-winner", TimeSpan.FromDays(7), "browser", "ip");
        b.RotateRefreshToken(old, old + "-loser", TimeSpan.FromDays(7), "browser", "ip");
        await first.SaveChangesAsync(Ct);

        // Both transactions read the active predecessor. The second UPDATE must wait
        // for the first transaction, then fail its IsRevoked=false predicate.
        var losingSave = second.SaveChangesAsync(Ct);
        await firstTransaction.CommitAsync(Ct);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => losingSave);
        await secondTransaction.RollbackAsync(Ct);

        await using var retryDb = fixture.Context(false);
        var response = await RefreshTokenHandler.Handle(new(old, "browser", "ip"), new UserRepository(retryDb),
            Tokens(), MsOptions.Create(new JWTOptions { AccessTokenLifetimeMinutes = 15, RefreshTokenLifetimeDays = 7 }),
            new UnitOfWork<AccountDbContext>(retryDb), Ct);

        response.IsSuccess.Should().BeTrue();
        response.Data.RefreshToken.Should().Be(winner.Token!.Token);
        response.Data.RefreshTokenExpiresAt.Should().BeCloseTo(winner.Token.ExpiryDate, TimeSpan.FromMicroseconds(1));
        var rows = await retryDb.RefreshTokens.AsNoTracking().Where(t => t.UserId == a.Id).ToArrayAsync(Ct);
        rows.Should().HaveCount(3);
        rows.Should().NotContain(t => t.Token == old + "-loser");
        rows.Count(t => t.IsActive).Should().Be(2);
    }

    [Fact]
    public async Task FailedRotationTransaction_LeavesPredecessorUsableAndNoReplacement()
    {
        var old = await SeedAsync();
        await using (var db = fixture.Context(false))
        {
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            var user = (await new UserRepository(db).GetByRefreshToken(old, Ct))!;
            user.RotateRefreshToken(old, "rolled-back", TimeSpan.FromDays(7), "browser", "ip");
            await db.SaveChangesAsync(Ct);
            await transaction.RollbackAsync(Ct);
        }
        await using var check = fixture.Context(false);
        var original = await check.RefreshTokens.SingleAsync(t => t.Token == old, Ct);
        original.IsActive.Should().BeTrue();
        original.ReplacedByTokenId.Should().BeNull();
        original.RotatedAtUtc.Should().BeNull();
        (await check.RefreshTokens.AnyAsync(t => t.Token == "rolled-back", Ct)).Should().BeFalse();
    }

    [Fact]
    public async Task ReloadedReplayOutsideWindow_RevokesOnlyDescendants()
    {
        var old = await SeedAsync();
        await using (var db = fixture.Context(false))
        {
            var user = (await new UserRepository(db).GetByRefreshToken(old, Ct))!;
            user.RotateRefreshToken(old, old + "-next", TimeSpan.FromDays(7), "browser", "ip", DateTime.UtcNow.AddMinutes(-1));
            await db.SaveChangesAsync(Ct);
        }
        await using (var db = fixture.Context(false))
        {
            var user = (await new UserRepository(db).GetByRefreshToken(old, Ct))!;
            user.RotateRefreshToken(old, "unused", TimeSpan.FromDays(7), "browser", "ip").Status
                .Should().Be(RefreshTokenRotationStatus.Reused);
            await db.SaveChangesAsync(Ct);
        }
        await using var check = fixture.Context(false);
        (await check.RefreshTokens.SingleAsync(t => t.Token == old + "-next", Ct)).IsActive.Should().BeFalse();
        (await check.RefreshTokens.SingleAsync(t => t.Token == old + "-other", Ct)).IsActive.Should().BeTrue();
    }

    private static IJWTTokenService Tokens()
    {
        var tokens = new Mock<IJWTTokenService>();
        tokens.Setup(x => x.GenerateRefreshToken()).Returns("unused-random-token");
        tokens.Setup(x => x.GenerateAccessToken(It.IsAny<User>())).Returns("access");
        return tokens.Object;
    }
}
