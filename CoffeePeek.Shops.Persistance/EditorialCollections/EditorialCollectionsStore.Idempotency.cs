using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CoffeePeek.Contract.Dtos.EditorialCollections;
using CoffeePeek.Shops.Application.Features.EditorialCollections;
using CoffeePeek.Shops.Domain.Aggregates.EditorialCollectionAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.EditorialCollections;

public sealed partial class EditorialCollectionsStore
{
    private static readonly JsonSerializerOptions ReceiptJson = new(JsonSerializerDefaults.Web);

    private async Task<EditorialCollectionAdminDto> ExecuteAsync(Guid actor, Guid requestId, string operation,
        Guid? collectionId, object request, Func<Task<EditorialCollection>> mutate, CancellationToken ct)
    {
        if (actor == Guid.Empty || requestId == Guid.Empty)
            throw new EditorialCollectionException("A nonempty requestId and authenticated actor are required.", 400, "INVALID_REQUEST_ID");
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            operation + ":" + collectionId?.ToString("N") + ":" + JsonSerializer.Serialize(request, request.GetType(), ReceiptJson))));
        await LockAsync("request:" + actor.ToString("N") + ":" + requestId.ToString("N"), ct);
        var receipt = await db.EditorialCollectionOperations.AsNoTracking()
            .SingleOrDefaultAsync(o => o.ActorId == actor && o.RequestId == requestId, ct);
        if (receipt != null)
        {
            if (receipt.Fingerprint != fingerprint)
                throw new EditorialCollectionException("requestId was already used for a different command.", 409, "IDEMPOTENCY_CONFLICT");
            return JsonSerializer.Deserialize<EditorialCollectionAdminDto>(receipt.ResponseJson, ReceiptJson)!;
        }
        if (collectionId.HasValue) await LockAsync("collection:" + collectionId.Value.ToString("N"), ct);
        var row = await mutate();
        await FlushAsync(ct);
        var result = await AdminDtoAsync(row, ct);
        db.EditorialCollectionOperations.Add(new(actor, requestId, row.Id, fingerprint, JsonSerializer.Serialize(result, ReceiptJson)));
        await FlushAsync(ct);
        return result;
    }

    private async Task LockAsync(string suffix, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql()) return;
        if (db.Database.CurrentTransaction == null)
            throw new InvalidOperationException("Editorial commands require the Wolverine outbox transaction.");
        var key = "editorial-collections:" + suffix;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
    }
}
