using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Domain.Entities;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.AccountDeletion;

/// <summary>
/// Call these methods only after taking the owner's advisory lock of the data being written. The cleanup marks and
/// deletes under that lock, so a write either commits first and is deleted, or waits and then sees the mark.
/// </summary>
internal static class DeletedAccountGuard
{
    internal static async Task EnsureNotDeletedAsync(ShopsDbContext db, Guid userId, CancellationToken ct)
    {
        if (await IsDeletedAsync(db, userId, ct)) throw new ConflictException("Account was deleted.", "ACCOUNT_DELETED", 409);
    }

    internal static Task<bool> IsDeletedAsync(ShopsDbContext db, Guid userId, CancellationToken ct) =>
        db.DeletedAccounts.AsNoTracking().AnyAsync(a => a.UserId == userId, ct);

    internal static async Task MarkAsync(ShopsDbContext db, Guid userId, CancellationToken ct)
    {
        if (await db.DeletedAccounts.FindAsync([userId], ct) != null) return;
        db.DeletedAccounts.Add(new DeletedAccount(userId, DateTime.UtcNow));
        await db.SaveChangesAsync(ct);
    }
}
