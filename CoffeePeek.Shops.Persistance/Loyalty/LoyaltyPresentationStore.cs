using System.Security.Cryptography;
using System.Text;
using CoffeePeek.Shops.Persistance.Configuration;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Loyalty;

public sealed partial class LoyaltyPresentationStore(ShopsDbContext db, LoyaltyProgramStore programs,
    ILoyaltyWorkAuthorization work, ILoyaltyPresentationTokens tokens, TimeProvider clock)
    : ILoyaltyPresentationStore, ILoyaltyPresentationBinding
{
    // Match PostgreSQL timestamp precision, including the first response before a request is replayed.
    private DateTime Now
    {
        get
        {
            var value = clock.GetUtcNow().UtcDateTime;
            return value.AddTicks(-(value.Ticks % 10));
        }
    }

    private static NotFoundException Missing() => new("Loyalty resource not found.", "RESOURCE_NOT_FOUND");
    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    private static void Actor(Guid actor)
    {
        if (actor == Guid.Empty) throw new UnauthorizedException("Authentication required.", "AUTH_REQUIRED");
    }

    public async Task<LoyaltyPresentationDto> IssueAsync(IssueLoyaltyPresentationCommand command, CancellationToken ct)
    {
        Actor(command.ActorId);
        if (command.RequestId == Guid.Empty) throw new ValidationException("Request id is required.", "INVALID_REQUEST");
        var owned = db.Set<LoyaltyMembership>().AsNoTracking()
            .Where(x => x.Id == command.MembershipId && x.UserId == command.ActorId);
        var business = await owned.Select(x => (Guid?)x.BusinessId).SingleOrDefaultAsync(ct) ?? throw Missing();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LoyaltyPersonLock.LockAsync(db, ct, command.ActorId);
        await programs.BusinessAsync(business, ct);
        var member = await owned.SingleOrDefaultAsync(ct) ?? throw Missing();
        var previous = await db.Set<LoyaltyPresentation>().AsNoTracking().SingleOrDefaultAsync(x =>
            x.BusinessId == business && x.UserId == command.ActorId && x.RequestId == command.RequestId, ct);
        if (previous != null && (previous.MembershipId != member.Id || previous.Purpose != command.Purpose || previous.CouponId != command.CouponId))
            throw new ConflictException("Presentation request changed.", "IDEMPOTENCY_CONFLICT");

        LoyaltyPresentation.ValidatePurpose(command.Purpose, command.CouponId);
        previous?.RequireLive(member, Now);
        await Eligibility(member, command.CouponId, null, null, ct);
        var now = Now;
        var id = previous?.Id ?? Guid.NewGuid();
        var token = tokens.Mint(id);
        var hash = Hash(token);
        if (previous != null)
        {
            previous.RequireLive(member, now);
            if (previous.TokenHash != hash) throw LoyaltyPresentation.Invalid();
            return new(token, now, previous.ExpiresAtUtc);
        }

        // A fresh user request replaces the previous unbound code; the old request cannot revive it.
        await db.Set<LoyaltyPresentation>().Where(x => x.BusinessId == business && x.MembershipId == member.Id &&
            x.OrderId == null && x.RevokedAtUtc == null).ExecuteUpdateAsync(set => set.SetProperty(x => x.RevokedAtUtc, now), ct);
        var row = new LoyaltyPresentation(id, member, command.RequestId, command.Purpose, command.CouponId, hash, now);
        db.Add(row);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(token, now, row.ExpiresAtUtc);
    }

    internal async Task<LoyaltyWorkPoint> RequireWorkAsync(Guid actor, Guid pointId, CancellationToken ct)
    {
        Actor(actor);
        var businesses = await db.Set<LoyaltyPoint>().Where(p => p.Id == pointId && p.IsActive)
            .Select(p => p.BusinessId).Take(2).ToArrayAsync(ct);
        if (businesses.Length != 1) throw Missing();
        return await work.RequirePointAsync(actor, businesses[0], pointId, ct);
    }

    private async Task<LoyaltyPresentation> AuthorizeAsync(ResolveLoyaltyPresentationQuery query, CancellationToken ct)
    {
        Actor(query.ActorId);
        if (query.Token is not { Length: 64 } || !query.Token.All(Uri.IsHexDigit)) throw LoyaltyPresentation.Invalid();
        var business = (await RequireWorkAsync(query.ActorId, query.PointId, ct)).BusinessId;
        var hash = Hash(query.Token);
        return await db.Set<LoyaltyPresentation>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.BusinessId == business && x.TokenHash == hash, ct) ?? throw LoyaltyPresentation.Invalid();
    }

    public async Task<LoyaltyResolvedPresentationDto> ResolveAsync(ResolveLoyaltyPresentationQuery query, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var result = await InspectForQuoteAsync(query, ct);
        var ids = result.Rule.EligibleDrinkIds.Concat(result.NextRule?.EligibleDrinkIds ?? [])
            .Concat(result.EligibleCoupons.SelectMany(coupon => coupon.DrinkIds)).Distinct().ToArray();
        var drinks = await db.Set<CoffeeDrinkDefinition>().AsNoTracking()
            .Where(drink => drink.IsActive && ids.Contains(drink.Id))
            .OrderBy(drink => drink.SortOrder).ThenBy(drink => drink.Id)
            .Select(drink => new LoyaltyRegisterDrinkDto(drink.Id, drink.NameRu, drink.NameEn)).ToArrayAsync(ct);
        await tx.CommitAsync(ct);
        return result with { RegisterDrinks = drinks };
    }

    internal async Task<LoyaltyResolvedPresentationDto> InspectForQuoteAsync(ResolveLoyaltyPresentationQuery query, CancellationToken ct) =>
        await Inspect(await AuthorizeAsync(query, ct), query.PointId, null, ct);

    private async Task<LoyaltyResolvedPresentationDto> Inspect(LoyaltyPresentation code, Guid point, Guid? order, CancellationToken ct)
    {
        var member = await db.Set<LoyaltyMembership>().AsNoTracking().SingleOrDefaultAsync(x => x.BusinessId == code.BusinessId &&
            x.Id == code.MembershipId && x.UserId == code.UserId, ct) ?? throw LoyaltyPresentation.Invalid();
        code.RequireLive(member, Now);
        var (rule, next, coupon, canAccrue, progress) = await Eligibility(member, code.CouponId, point, order, ct);
        var now = Now;
        code.RequireLive(member, now);
        if (coupon is not null && coupon.ExpiresAtUtc <= now) throw Unavailable();
        return new(member.Id, member.ProgramId, point, code.Purpose, progress, rule, next,
            coupon is null ? [] : [coupon], canAccrue, now, code.ExpiresAtUtc);
    }

    // Only the quote transaction binds. No HTTP controller can consume a token just by reading it.
    public async Task BindAsync(ResolveLoyaltyPresentationQuery request, Guid orderId, string fingerprint, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Bind inside the Shops quote transaction.");
        var code = await AuthorizeAsync(request, ct);
        var order = await db.Set<LoyaltyOrder>().AsNoTracking().SingleOrDefaultAsync(x => x.BusinessId == code.BusinessId &&
            x.Id == orderId && x.ActorId == request.ActorId && x.MembershipId == code.MembershipId &&
            x.PointId == request.PointId && x.SelectedCouponId == code.CouponId, ct) ?? throw LoyaltyPresentation.Invalid();
        if (order.Fingerprint != fingerprint) throw new ConflictException("Order changed.", "IDEMPOTENCY_CONFLICT");
        if (code.OrderId == order.Id) return;
        if (order.State != LoyaltyOrderState.Reserved || order.ExpiresAtUtc <= Now) throw LoyaltyPresentation.Invalid();
        await Inspect(code, request.PointId, order.Id, ct);
        if (await db.Set<LoyaltyPresentation>().AnyAsync(x =>
            x.BusinessId == code.BusinessId && x.OrderId == order.Id, ct)) throw LoyaltyPresentation.Invalid();
        var now = Now;
        if (order.ExpiresAtUtc <= now) throw LoyaltyPresentation.Invalid();
        var changed = await db.Set<LoyaltyPresentation>().Where(x => x.Id == code.Id && x.OrderId == null &&
            x.RevokedAtUtc == null && x.ExpiresAtUtc > now).ExecuteUpdateAsync(set => set.SetProperty(x => x.OrderId, order.Id), ct);
        if (changed != 1) throw LoyaltyPresentation.Invalid();
    }
}
