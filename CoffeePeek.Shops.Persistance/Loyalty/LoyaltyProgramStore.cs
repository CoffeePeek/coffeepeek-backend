using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
using CoffeePeek.Shops.Persistance.Configuration;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
namespace CoffeePeek.Shops.Persistance.Loyalty;
public sealed partial class LoyaltyProgramStore(ShopsDbContext db, ILoyaltyShopAccess shops,
    ILoyaltyShopDirectory directory, ILoyaltyDrinkEligibility drinks, ILoyaltyPageCodec pages, TimeProvider clock)
    : ILoyaltyProgramWriter, ILoyaltyProgramReader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private async Task<T> OwnerCommand<T>(Guid actor, Guid businessId, Guid request, string operation,
        object payload, Func<Task<T>> action, CancellationToken ct)
    {
        Identity(actor, request);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LoyaltyPersonLock.LockAsync(db, ct, actor);
        await OwnerAsync(actor, businessId, ct);
        var hash = Hash(payload);
        var replay = await ReceiptAsync<T>(actor, businessId, request, operation, hash, ct);
        if (replay is not null) { await tx.CommitAsync(ct); return replay; }
        var result = await action();
        db.Add(new LoyaltyOperationReceipt(businessId, actor, request, operation, hash, JsonSerializer.Serialize(result, Json), Now));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }
    internal async Task<T?> ReceiptAsync<T>(Guid actor, Guid businessId, Guid request, string operation, string hash, CancellationToken ct)
    {
        var row = await db.Set<LoyaltyOperationReceipt>().AsNoTracking().SingleOrDefaultAsync(x => x.BusinessId == businessId &&
            x.ActorId == actor && x.RequestId == request && x.Operation == operation, ct);
        if (row is null) return default;
        if (row.Fingerprint != hash) throw new ConflictException("Request id was reused.", "IDEMPOTENCY_CONFLICT");
        return JsonSerializer.Deserialize<T>(row.ResponseJson, Json)!;
    }
    internal async Task<LoyaltyBusiness> BusinessAsync(Guid id, CancellationToken ct, LoyaltyBusinessLock held = LoyaltyBusinessLock.Exclusive)
    {
        var rows = held switch
        {
            LoyaltyBusinessLock.None => db.Set<LoyaltyBusiness>().Where(x => x.Id == id),
            LoyaltyBusinessLock.Shared => db.Set<LoyaltyBusiness>().FromSqlInterpolated($"SELECT * FROM \"LoyaltyBusinesses\" WHERE \"Id\" = {id} FOR SHARE"),
            _ => db.Set<LoyaltyBusiness>().FromSqlInterpolated($"SELECT * FROM \"LoyaltyBusinesses\" WHERE \"Id\" = {id} FOR UPDATE")
        };
        return await rows.AsNoTracking().SingleOrDefaultAsync(ct) ?? throw Missing();
    }
    internal async Task<LoyaltyBusiness> OwnerAsync(Guid actor, Guid id, CancellationToken ct, LoyaltyBusinessLock held = LoyaltyBusinessLock.Exclusive)
    {
        var business = await BusinessAsync(id, ct, held);
        if (actor == Guid.Empty || business.OwnerUserId != actor) throw Missing();
        var points = await db.Set<LoyaltyPoint>().AsNoTracking().Where(x => x.BusinessId == id && x.IsActive).ToArrayAsync(ct);
        var bindings = await shops.ReadAsync(actor, points.Select(x => x.ShopId).ToArray(), held != LoyaltyBusinessLock.None, ct);
        if (points.Length == 0 || points.Any(p => !bindings.Any(s => s.ShopId == p.ShopId && s.OwnershipRevision == p.OwnerBindingRevision)))
            throw new ForbiddenException("Business ownership changed.", "WORK_ACCESS_REVOKED");
        return business;
    }
    private async Task ScopeAsync(Guid businessId, Guid[] pointIds, CancellationToken ct)
    {
        if (await db.Set<LoyaltyPoint>().CountAsync(x => x.BusinessId == businessId && pointIds.Contains(x.Id) && x.IsActive, ct) != pointIds.Length)
            throw Missing();
    }
    private static void Identity(Guid actor, Guid request)
    {
        if (actor == Guid.Empty) throw new UnauthorizedException("Authentication required.");
        if (request == Guid.Empty) throw new ValidationException("Request id is required.");
    }
    private static Guid[] Ids(Guid[]? ids, int max)
    {
        if (ids is null || ids.Length is < 1 || ids.Length > max || ids.Any(x => x == Guid.Empty))
            throw new ValidationException("Invalid or oversized identity set.");
        return ids.Distinct().OrderBy(x => x).ToArray();
    }
    private static LoyaltyRuleInput Normalize(LoyaltyRuleInput value)
    {
        if (value is null) throw new ValidationException("Rules required.");
        // A permanent discount has no round: the drinks that count are the discounted ones.
        if (value.BenefitKind == LoyaltyBenefitKind.PermanentDiscount) value = value with { Threshold = 1, EligibleDrinkIds = value.RewardDrinkIds };
        return value with { Name = value.Name?.Trim() ?? "", EligibleDrinkIds = Ids(value.EligibleDrinkIds, 200), RewardDrinkIds = Ids(value.RewardDrinkIds, 200), PointIds = Ids(value.PointIds, 50) };
    }
    private static LoyaltyCampaignInput Normalize(LoyaltyCampaignInput value) => value is null ? throw new ValidationException("Terms required.") :
        value with { Name = value.Name?.Trim() ?? "", DrinkIds = Ids(value.DrinkIds, 200), PointIds = Ids(value.PointIds, 50) };
    internal static string Hash(object value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, Json))));
    private static NotFoundException Missing() => new("Loyalty resource not found.", "RESOURCE_NOT_FOUND");
    private async Task<LoyaltyProgram> ProgramAsync(Guid business, Guid id, CancellationToken ct) =>
        await db.Set<LoyaltyProgram>().SingleOrDefaultAsync(x => x.BusinessId == business && x.Id == id, ct) ?? throw Missing();
    private async Task<LoyaltyCampaign> CampaignAsync(Guid business, Guid id, CancellationToken ct) =>
        await db.Set<LoyaltyCampaign>().SingleOrDefaultAsync(x => x.BusinessId == business && x.Id == id, ct) ?? throw Missing();
    private static LoyaltyProgramDraft Draft(Guid business, Guid program, LoyaltyRuleInput input) =>
        new(business, program, input.Name, input.Threshold, input.EligibleDrinkIds, input.RewardDrinkIds, input.PointIds, input.DiscountedAccrual, input.RewardValidityDays,
            new(input.BenefitKind, input.DiscountPercent, input.StampIntervalHours, input.PrintedQrStamps, input.StampValidityDays));
}
