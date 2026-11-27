using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Shops.Persistance.Attribution;

internal static class AttributionDatabaseLocks
{
    private static long Key(string key) => BinaryPrimitives.ReadInt64BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes("coffeepeek-attribution:" + key)));
    public static Task AcquireAsync(ShopsDbContext db, string key, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({Key(key)})", ct);
    public static Task<bool> TryAsync(ShopsDbContext db, string key, CancellationToken ct) =>
        db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock({Key(key)}) AS \"Value\"").SingleAsync(ct);
}
