using CoffeePeek.Account.Application.Common.Options;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Account.Persistence.Repositories;
using CoffeePeek.Shared.Domain.Interfaces.Infrastructure;
using Moq;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Persistence.Data;
using CoffeePeek.Shared.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace CoffeePeek.Account.Infrastructure.Tests.Persistence;

public sealed class UsernameConflictMappingTests
{
    [Fact]
    public async Task AvailabilityExcludesTheCurrentUserAndAlwaysReadsFreshDatabaseState()
    {
        var options = new DbContextOptionsBuilder<AccountDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AccountDbContext(options);
        var owner = User.CreateExternal("owner@example.com", "GoogleProvider", "owner", "Original");
        var other = User.CreateExternal("other@example.com", "GoogleProvider", "other", "Taken");
        db.Users.AddRange(owner, other);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var cache = new Mock<ICacheService>(MockBehavior.Strict);
        var repository = new CachedUserRepository(new UserRepository(db), cache.Object);

        Assert.False(await repository.IsUsernameTaken("Original", owner.Id, TestContext.Current.CancellationToken));
        Assert.True(await repository.IsUsernameTaken("Taken", owner.Id, TestContext.Current.CancellationToken));
        other.UpdateUsername(Username.Create("Moved"));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.False(await repository.IsUsernameTaken("Taken", owner.Id, TestContext.Current.CancellationToken));
        Assert.True(await repository.IsUsernameTaken("Moved", owner.Id, TestContext.Current.CancellationToken));
        cache.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UsernameConstraintRaceBecomesPreciseNonRetryableBusinessConflict(bool publicAddressesEnabled)
    {
        var database = Guid.NewGuid().ToString();
        var fault = new FailingSaveInterceptor(new DbUpdateException("save failed",
            new PostgresException("duplicate", "ERROR", "ERROR", "23505", constraintName: "IX_Users_Username")));
        var options = new DbContextOptionsBuilder<AccountDbContext>().UseInMemoryDatabase(database)
            .AddInterceptors(fault).Options;
        await using var db = new AccountDbContext(options, Microsoft.Extensions.Options.Options.Create(new PublicAddressOptions { Enabled = publicAddressesEnabled }));
        var user = User.CreateExternal("original@example.com", "GoogleProvider", "subject", "Original");
        db.Users.Add(user);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var originalSlug = user.PublicSlug;
        Assert.True(user.UsernameSelectionRequired);
        user.UpdateUsername(Username.Create("Taken"));
        Assert.False(user.UsernameSelectionRequired);
        fault.Enabled = true;

        var error = await Assert.ThrowsAsync<ConflictException>(() => new UnitOfWork<AccountDbContext>(db)
            .SaveChangesAsync(TestContext.Current.CancellationToken));

        Assert.Equal("USERNAME_TAKEN", error.ErrorCode);
        Assert.False(TransientDbConflict.Matches(error));
        Assert.Equal(1, fault.Attempts);
        Assert.Empty(db.ChangeTracker.Entries());
        await using var verify = new AccountDbContext(options);
        var saved = await verify.Users.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Original", saved.Username.Value);
        Assert.Equal(originalSlug, saved.PublicSlug);
        Assert.Empty(saved.UsernameChangeHistoryUtc);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProvisionalOAuthUsernameCollisionKeepsAllocationRetryAndOriginalDiagnostic(bool publicAddressesEnabled)
    {
        var original = new DbUpdateException("save failed", new PostgresException("duplicate", "ERROR", "ERROR", "23505",
            constraintName: "IX_Users_Username"));
        var fault = new FailingSaveInterceptor(original) { Enabled = true };
        var options = new DbContextOptionsBuilder<AccountDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(fault).Options;
        await using var db = new AccountDbContext(options, Microsoft.Extensions.Options.Options.Create(
            new PublicAddressOptions { Enabled = publicAddressesEnabled }));
        var generated = User.CreateExternal("generated@example.com", "GoogleProvider", "provisional");
        db.Users.Add(generated);
        Assert.True(generated.UsernameSelectionRequired);

        var conflict = await Assert.ThrowsAsync<ConflictException>(() => new UnitOfWork<AccountDbContext>(db)
            .SaveChangesAsync(TestContext.Current.CancellationToken));

        Assert.Null(conflict.ErrorCode);
        Assert.Same(original, conflict.InnerException);
        Assert.True(TransientDbConflict.Matches(conflict));
        Assert.Equal(1, fault.Attempts);
    }

    [Theory]
    [InlineData("IX_Users_Email", "23505", true)]
    [InlineData("IX_Users_Slug", "23505", true)]
    [InlineData("IX_Shops_Slug", "23505", true)]
    [InlineData("IX_Users_Username", "40001", true)]
    [InlineData("IX_Users_Username", "23503", false)]
    public async Task OtherDatabaseFailuresKeepTheirDiagnosticAndRetryClassification(string constraint, string code, bool retryable)
    {
        var original = new DbUpdateException("save failed",
            new PostgresException("database failure", "ERROR", "ERROR", code, constraintName: constraint));
        var fault = new FailingSaveInterceptor(original) { Enabled = true };
        var options = new DbContextOptionsBuilder<AccountDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(fault).Options;
        await using var db = new AccountDbContext(options);
        var error = await Assert.ThrowsAsync<ConflictException>(() => new UnitOfWork<AccountDbContext>(db)
            .SaveChangesAsync(TestContext.Current.CancellationToken));

        Assert.Null(error.ErrorCode);
        Assert.Same(original, error.InnerException);
        Assert.Equal(retryable, TransientDbConflict.Matches(error));
        Assert.Equal(1, fault.Attempts);
    }

    private sealed class FailingSaveInterceptor(Exception failure) : SaveChangesInterceptor
    {
        public bool Enabled { get; set; }
        public int Attempts { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!Enabled) return ValueTask.FromResult(result);
            Attempts++;
            return ValueTask.FromException<InterceptionResult<int>>(failure);
        }
    }
}
