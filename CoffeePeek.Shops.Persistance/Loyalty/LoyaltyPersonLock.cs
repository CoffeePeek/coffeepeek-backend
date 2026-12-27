using CoffeePeek.Shops.Persistance.AccountDeletion;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Loyalty;

/// <summary>
/// Take it before the business row: the account cleanup holds the person's lock while it changes rows of every café.
/// </summary>
internal static class LoyaltyPersonLock
{
    /// <summary>For writes that store these people's ids. Rejects a deleted account.</summary>
    internal static async Task LockAsync(ShopsDbContext db, CancellationToken ct, params Guid[] people)
    {
        await AcquireAsync(db, people, ct);
        foreach (var person in people) await DeletedAccountGuard.EnsureNotDeletedAsync(db, person, ct);
    }

    /// <summary>Account cleanup: later writes about this person are rejected once the transaction commits.</summary>
    internal static async Task LockForAccountDeletionAsync(ShopsDbContext db, Guid person, CancellationToken ct)
    {
        await AcquireAsync(db, [person], ct);
        await DeletedAccountGuard.MarkAsync(db, person, ct);
    }

    /// <summary>Several people are locked in one order, so two requests about the same pair cannot block each other.</summary>
    internal static async Task AcquireAsync(ShopsDbContext db, IEnumerable<Guid> people, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction == null) throw new InvalidOperationException("Loyalty writes require the owning transaction.");
        foreach (var key in people.Distinct().Select(x => "loyalty-person:" + x.ToString("N")).Order(StringComparer.Ordinal))
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
    }
}
