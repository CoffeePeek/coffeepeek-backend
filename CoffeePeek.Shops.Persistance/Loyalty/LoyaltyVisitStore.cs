using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Loyalty;

/// <summary>The café shows a QR, the guest scans it and confirms the drink. Independent of check-in publication.</summary>
public sealed partial class LoyaltyVisitStore(ShopsDbContext db, LoyaltyProgramStore programs, ILoyaltyShopAccess shops,
    ILoyaltyShopDirectory directory, ILoyaltyWorkAuthorization work, ILoyaltyVisitCodes codes, ILoyaltyPageCodec pages, TimeProvider clock)
    : ILoyaltyVisitStore
{
    private static readonly TimeSpan PhoneQrRefresh = TimeSpan.FromSeconds(60);
    // A guest who scans in the last second still needs time for the app to open.
    private static readonly TimeSpan PhoneQrLifetime = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan VisitLifetime = TimeSpan.FromMinutes(15);

    private sealed record Cafe(LoyaltyBusiness Business, Guid PointId, LoyaltyShopPublicInfo Shop, LoyaltyProgram Program, LoyaltyRuleVersion Current);
    private sealed record Card(LoyaltyMembership? Member, LoyaltyRuleVersion Rule, int Stamps, bool Expired)
    {
        public bool Permanent => Rule.BenefitKind == LoyaltyBenefitKind.PermanentDiscount;
        public LoyaltyVisitResult Next => Permanent || Stamps == Rule.Threshold ? LoyaltyVisitResult.Benefit : LoyaltyVisitResult.Stamp;
        public Guid[] DrinkIds => Next == LoyaltyVisitResult.Benefit ? Rule.RewardDrinkIds : Rule.EligibleDrinkIds;
        public int StampsNeeded => Permanent ? 0 : Rule.Threshold;
    }
    private sealed record Limit(Guid VisitId, DateTime EndsAtUtc);
    private sealed record Source(LoyaltyQrKind Qr, Guid? ShownBy, bool Expired);

    // Match PostgreSQL timestamp precision, so a retry returns exactly the first answer.
    private DateTime Now
    {
        get
        {
            var value = clock.GetUtcNow().UtcDateTime;
            return value.AddTicks(-(value.Ticks % 10));
        }
    }

    private static NotFoundException Missing() => new("Loyalty resource not found.", "RESOURCE_NOT_FOUND");
    private static void Actor(Guid actor)
    {
        if (actor == Guid.Empty) throw new UnauthorizedException("Authentication required.", "AUTH_REQUIRED");
    }

    private async Task<LoyaltyPoint> PointAsync(Guid shop, CancellationToken ct) =>
        await db.Set<LoyaltyPoint>().AsNoTracking().SingleOrDefaultAsync(x => x.ShopId == shop && x.IsActive, ct) ?? throw Missing();

    private async Task<LoyaltyShopPublicInfo> ShopAsync(Guid shop, CancellationToken ct) =>
        (await directory.ReadPublicAsync([shop], ct)).SingleOrDefault() ?? throw Missing();

    private async Task<Cafe> CafeAsync(LoyaltyBusiness business, LoyaltyPoint point, bool locked, CancellationToken ct)
    {
        if ((await programs.ValidPoints(business.Id, [point.Id], ct, locked)).Length != 1) throw Missing();
        var program = await db.Set<LoyaltyProgram>().AsNoTracking().SingleOrDefaultAsync(p => p.BusinessId == business.Id &&
            (p.Status == LoyaltyProgramStatus.Active || p.Status == LoyaltyProgramStatus.Paused) &&
            db.Set<LoyaltyRulePoint>().Any(r => r.BusinessId == business.Id && r.PointId == point.Id &&
                r.RuleVersionId == p.CurrentRuleVersionId), ct) ?? throw Missing();
        return new(business, point.Id, await ShopAsync(point.ShopId, ct), program,
            await RuleAsync(business.Id, program.CurrentRuleVersionId!.Value, ct));
    }

    private Task<LoyaltyRuleVersion> RuleAsync(Guid business, Guid id, CancellationToken ct) =>
        db.Set<LoyaltyRuleVersion>().AsNoTracking().SingleAsync(x => x.BusinessId == business && x.Id == id, ct);

    /// <summary>The café, stamp limit and printed QR switch follow today's rules; a started round keeps its own drinks and benefit.</summary>
    private async Task<Card> CardAsync(Cafe cafe, Guid guest, CancellationToken ct)
    {
        var member = await db.Set<LoyaltyMembership>().SingleOrDefaultAsync(x => x.BusinessId == cafe.Business.Id &&
            x.ProgramId == cafe.Program.Id && x.UserId == guest, ct);
        if (member is null || member.Progress == 0) return new(member, cafe.Current, 0, false);
        var rule = member.RuleVersionId == cafe.Current.Id ? cafe.Current : await RuleAsync(member.BusinessId, member.RuleVersionId, ct);
        if (rule.StampValidityDays is { } days)
        {
            var last = await db.Set<LoyaltyLedgerEntry>().Where(x => x.BusinessId == member.BusinessId && x.MembershipId == member.Id &&
                x.StampDelta > 0 && !db.Set<LoyaltyLedgerEntry>().Any(c => c.BusinessId == x.BusinessId && c.OriginEntryId == x.Id &&
                    c.Kind == LoyaltyLedgerKind.Correction)).MaxAsync(x => (DateTime?)x.CreatedAtUtc, ct);
            if (last?.AddDays(days) <= Now) return new(member, cafe.Current, 0, true);
        }
        return new(member, rule, member.Progress, false);
    }

    /// <summary>A gift and a cancelled stamp count too: one order cannot bring both the last stamp and the gift.</summary>
    private async Task<Limit?> LimitAsync(Cafe cafe, Card card, CancellationToken ct)
    {
        if (card.Member is not { } member || card.Permanent) return null;
        var last = await db.Set<LoyaltyVisit>().Where(x => x.BusinessId == member.BusinessId && x.MembershipId == member.Id &&
            x.PointId == cafe.PointId).OrderByDescending(x => x.CreatedAtUtc).Select(x => new { x.Id, x.CreatedAtUtc }).FirstOrDefaultAsync(ct);
        return last?.CreatedAtUtc.AddHours(cafe.Current.StampIntervalHours) is { } end && end > Now ? new(last.Id, end) : null;
    }

    /// <summary>Only people who may show this café's QR today, so revoking access also stops a code already on screen.</summary>
    private async Task<Guid[]> PresentersAsync(LoyaltyBusiness business, Guid point, CancellationToken ct)
    {
        Guid[] people = [business.OwnerUserId, .. await db.Set<LoyaltyStaffGrant>().Where(x => x.BusinessId == business.Id && x.IsActive &&
            db.Set<LoyaltyGrantPoint>().Any(g => g.BusinessId == business.Id && g.GrantId == x.Id && g.PointId == point))
            .Select(x => x.UserId).ToArrayAsync(ct)];
        var deleted = await db.DeletedAccounts.Where(x => people.Contains(x.UserId)).Select(x => x.UserId).ToArrayAsync(ct);
        return [.. people.Except(deleted)];
    }

    private async Task<Source?> SourceAsync(string code, Cafe cafe, LoyaltyCodePurpose printed, LoyaltyCodePurpose phone,
        Guid[] scope, CancellationToken ct)
    {
        if (codes.Matches(code, printed, out var expiry, scope)) return new(LoyaltyQrKind.Printed, null, expiry <= Now);
        foreach (var user in await PresentersAsync(cafe.Business, cafe.PointId, ct))
            if (codes.Matches(code, phone, out expiry, [.. scope, user])) return new(LoyaltyQrKind.Phone, user, expiry <= Now);
        return null;
    }

    private Task<LoyaltyVisitDrinkDto[]> DrinksAsync(Guid[] ids, CancellationToken ct) =>
        db.Set<CoffeeDrinkDefinition>().AsNoTracking().Where(x => x.IsActive && ids.Contains(x.Id))
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Id)
            .Select(x => new LoyaltyVisitDrinkDto(x.Id, x.Slug, x.NameRu, x.NameEn)).ToArrayAsync(ct);
}
