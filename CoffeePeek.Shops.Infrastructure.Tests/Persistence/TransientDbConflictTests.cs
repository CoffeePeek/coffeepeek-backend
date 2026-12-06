using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Persistence.Extensions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CoffeePeek.Shops.Infrastructure.Tests.Persistence;

public class TransientDbConflictTests
{
    [Theory]
    [InlineData("23505", true)]  // unique violation: competing insert committed
    [InlineData("40001", true)]  // serialization failure
    [InlineData("23503", false)] // FK violation: permanent
    [InlineData("22003", false)] // numeric overflow: permanent (e.g. bogus parsed menu price)
    public void OnlyTransientPostgresErrorsAreRetried(string sqlState, bool expected)
    {
        var ex = new ConflictException("conflict",
            new DbUpdateException("save failed", new PostgresException("x", "ERROR", "ERROR", sqlState)));

        TransientDbConflict.Matches(ex).Should().Be(expected);
    }

    [Theory]
    [InlineData("IX_Users_Username", true)]
    [InlineData("IX_Users_Slug", true)]
    [InlineData("IX_Shops_Slug", true)]
    [InlineData("IX_Users_Email", true)]
    public void RawUniqueRacesRemainRetryableWithoutAnExplicitPermanentBusinessConflict(string constraint, bool expected)
    {
        var postgres = new PostgresException("duplicate", "ERROR", "ERROR", "23505", constraintName: constraint);
        TransientDbConflict.Matches(postgres).Should().Be(expected);
        TransientDbConflict.Matches(new ConflictException("conflict", new DbUpdateException("save failed", postgres)))
            .Should().Be(expected);
    }

    [Theory]
    [InlineData("USERNAME_TAKEN", null, false)]
    [InlineData("USERNAME_TAKEN", 409, false)]
    [InlineData("OTHER_CODE", 409, true)]
    [InlineData("USERNAME_TAKEN", 503, true)]
    public void ExplicitOccupiedNameConflictOverridesOnlyTheKnownBusinessCase(string code, int? status, bool retryable)
    {
        var database = new DbUpdateException("save failed", new PostgresException("duplicate", "ERROR", "ERROR", "23505",
            constraintName: "IX_Users_Username"));
        var conflict = new ConflictException("conflict", database, code, status);
        TransientDbConflict.Matches(conflict).Should().Be(retryable);
        TransientDbConflict.Matches(new InvalidOperationException("outer wrapper", conflict)).Should().Be(retryable);
    }

    [Fact]
    public void ConcurrencyConflict_IsRetried() =>
        TransientDbConflict.Matches(new DbUpdateConcurrencyException()).Should().BeTrue();
}
