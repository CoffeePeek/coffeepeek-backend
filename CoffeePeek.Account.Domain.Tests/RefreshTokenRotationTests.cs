using CoffeePeek.Account.Domain.Entities;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using FluentAssertions;
using Xunit;

namespace CoffeePeek.Account.Domain.Tests;

public sealed class RefreshTokenRotationTests
{
    private static User CreateUser()
    {
        var user = User.CreateExternal("rotation@example.com", "Google", "subject");
        user.AddSession("old", TimeSpan.FromDays(7), "browser", "ip");
        user.AddSession("other-device", TimeSpan.FromDays(7), "mobile", "other-ip");
        return user;
    }

    [Fact]
    public void Retry_ReturnsCommittedSuccessorWithoutExtendingExpiryOrCreatingSession()
    {
        var user = CreateUser();
        var now = DateTime.UtcNow;
        var first = user.RotateRefreshToken("old", "new", TimeSpan.FromDays(7), "browser", "ip", now);
        var retry = user.RotateRefreshToken("old", "unused", TimeSpan.FromDays(7), "browser", "ip", now.AddSeconds(29));

        retry.Status.Should().Be(RefreshTokenRotationStatus.Replayed);
        retry.Token.Should().BeSameAs(first.Token);
        retry.Token!.ExpiryDate.Should().Be(now.AddDays(7));
        user.RefreshTokens.Should().HaveCount(3);
        user.RefreshTokens.Count(t => t.IsActive).Should().Be(2);
    }

    [Fact]
    public void LateRetryAfterSuccessorRotated_ReturnsCurrentTipWithinOriginalWindow()
    {
        var user = CreateUser();
        var now = DateTime.UtcNow;
        user.RotateRefreshToken("old", "second", TimeSpan.FromDays(7), "browser", "ip", now);
        var next = user.RotateRefreshToken("second", "third", TimeSpan.FromDays(7), "browser", "ip", now.AddSeconds(1));

        var retry = user.RotateRefreshToken("old", "unused", TimeSpan.FromDays(7), "browser", "ip", now.AddSeconds(2));

        retry.Status.Should().Be(RefreshTokenRotationStatus.Replayed);
        retry.Token.Should().BeSameAs(next.Token);
    }

    [Theory]
    [InlineData(30, "browser", "ip")]
    [InlineData(1, "different-browser", "ip")]
    [InlineData(1, "browser", "different-ip")]
    public void UnsafeReplay_RevokesOnlyItsOwnChain(int seconds, string device, string ip)
    {
        var user = CreateUser();
        var now = DateTime.UtcNow;
        user.RotateRefreshToken("old", "new", TimeSpan.FromDays(7), "browser", "ip", now);
        var result = user.RotateRefreshToken("old", "unused", TimeSpan.FromDays(7), device, ip, now.AddSeconds(seconds));

        result.Status.Should().Be(RefreshTokenRotationStatus.Reused);
        result.Token.Should().BeNull();
        user.RefreshTokens.Single(t => t.Token == "new").IsActive.Should().BeFalse();
        user.RefreshTokens.Single(t => t.Token == "other-device").IsActive.Should().BeTrue();
    }

    [Fact]
    public void ExpiredToken_PreservesOtherSessions()
    {
        var user = CreateUser();
        user.AddSession("expired", TimeSpan.FromSeconds(-1), "browser", "ip");

        var result = user.RotateRefreshToken("expired", "unused", TimeSpan.FromDays(7), "browser", "ip");

        result.Status.Should().Be(RefreshTokenRotationStatus.Expired);
        result.Token.Should().BeNull();
        user.RefreshTokens.Count(t => t.IsActive).Should().Be(2);
    }

    [Fact]
    public void LogoutOfSuccessor_PreventsReplayFromResurrectingSession()
    {
        var user = CreateUser();
        var now = DateTime.UtcNow;
        user.RotateRefreshToken("old", "new", TimeSpan.FromDays(7), "browser", "ip", now);
        user.Logout("new");

        var retry = user.RotateRefreshToken("old", "unused", TimeSpan.FromDays(7), "browser", "ip", now.AddSeconds(1));

        retry.Status.Should().Be(RefreshTokenRotationStatus.Reused);
        retry.Token.Should().BeNull();
        user.RefreshTokens.Single(t => t.Token == "other-device").IsActive.Should().BeTrue();
    }

    [Fact]
    public void RepeatedRetry_DoesNotMoveTheReplayDeadline()
    {
        var user = CreateUser();
        var now = DateTime.UtcNow;
        user.RotateRefreshToken("old", "new", TimeSpan.FromDays(7), "browser", "ip", now);
        user.RotateRefreshToken("old", "unused", TimeSpan.FromDays(7), "browser", "ip", now.AddSeconds(29)).Status
            .Should().Be(RefreshTokenRotationStatus.Replayed);

        var late = user.RotateRefreshToken("old", "unused", TimeSpan.FromDays(7), "browser", "ip", now.AddSeconds(31));

        late.Status.Should().Be(RefreshTokenRotationStatus.Reused);
        late.Token.Should().BeNull();
        user.RefreshTokens.Single(t => t.Token == "other-device").IsActive.Should().BeTrue();
    }

    [Fact]
    public void RetryOfTokenRotatedJustBeforeExpiry_CanRecoverTheReplacement()
    {
        var user = CreateUser();
        var predecessor = user.RefreshTokens.Single(t => t.Token == "old");
        var rotationTime = predecessor.ExpiryDate.AddSeconds(-1);
        var first = user.RotateRefreshToken("old", "new", TimeSpan.FromDays(7), "browser", "ip", rotationTime);

        var retry = user.RotateRefreshToken("old", "unused", TimeSpan.FromDays(7), "browser", "ip", rotationTime.AddSeconds(2));

        retry.Status.Should().Be(RefreshTokenRotationStatus.Replayed);
        retry.Token.Should().BeSameAs(first.Token);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LogoutUsingPredecessor_RevokesSuccessorAndPreventsRetry(bool admin)
    {
        var user = CreateUser();
        var predecessorId = user.RefreshTokens.Single(t => t.Token == "old").Id;
        var now = DateTime.UtcNow;
        user.RotateRefreshToken("old", "new", TimeSpan.FromDays(7), "browser", "ip", now);
        if (admin)
            user.RevokeSession(predecessorId).Should().BeTrue();
        else
            user.Logout("old");

        var retry = user.RotateRefreshToken("old", "unused", TimeSpan.FromDays(7), "browser", "ip", now.AddSeconds(1));

        retry.Token.Should().BeNull();
        user.RefreshTokens.Single(t => t.Token == "new").IsActive.Should().BeFalse();
        user.RefreshTokens.Single(t => t.Token == "other-device").IsActive.Should().BeTrue();
    }
}
