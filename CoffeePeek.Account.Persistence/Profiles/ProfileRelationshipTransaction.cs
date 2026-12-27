using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using CoffeePeek.Account.Persistence.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Persistence.Profiles;

// Follow and block writes share a pair lock, so a racing follow cannot survive a block.
internal static class ProfileRelationshipTransaction
{
    public static async Task RunAsync(AccountDbContext db, Guid first, Guid second, Func<Task> write, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql()) { await write(); return; }
        var key = Key(first, second);
        var ownsTransaction = db.Database.CurrentTransaction is null;
        await using var transaction = ownsTransaction ? await db.Database.BeginTransactionAsync(ct) : null;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({key})", ct);
        await write();
        if (transaction is not null) await transaction.CommitAsync(ct);
    }

    /// <summary>Takes the locks <see cref="RunAsync"/> takes for each single user, in the given order, until the current transaction ends.</summary>
    public static async Task LockUsersAsync(AccountDbContext db, IReadOnlyCollection<Guid> users, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql() || users.Count == 0) return;
        var keys = users.Select(id => Key(id, id)).ToArray();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(k) FROM unnest({keys}) AS k", ct);
    }

    private static long Key(Guid first, Guid second)
    {
        var pair = new[] { first.ToString("N"), second.ToString("N") }.Order(StringComparer.Ordinal);
        return BinaryPrimitives.ReadInt64BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(":", pair))));
    }
}
