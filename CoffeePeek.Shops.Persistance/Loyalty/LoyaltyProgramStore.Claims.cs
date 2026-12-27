using System.Text.Json;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Loyalty;

public sealed partial class LoyaltyProgramStore
{
    public async Task<LoyaltyClaimedCouponDto> ClaimAsync(ClaimLoyaltyCampaignCommand command, CancellationToken ct)
    {
        const string operation = "ClaimCampaign";
        var (actor, campaignId, request) = command;
        if (actor == Guid.Empty) throw new UnauthorizedException("Authentication required.", "AUTH_REQUIRED");
        if (campaignId == Guid.Empty || request == Guid.Empty)
            throw new ValidationException("Campaign and request ids are required.", "INVALID_REQUEST");

        var target = await db.Set<LoyaltyCampaign>().Where(x => x.Id == campaignId && x.Published)
            .Select(x => new { x.BusinessId, x.ProgramId }).SingleOrDefaultAsync(ct) ?? throw Missing();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LoyaltyPersonLock.LockAsync(db, ct, actor);
        // Same lock order as program pause and campaign stop. Read fresh state after waiting.
        var business = target.BusinessId;
        await BusinessAsync(business, ct);
        var member = await db.Set<LoyaltyMembership>().AsNoTracking().SingleOrDefaultAsync(x =>
            x.BusinessId == business && x.ProgramId == target.ProgramId && x.UserId == actor, ct) ?? throw Missing();
        var hash = Hash(new { command.CampaignId });
        var receipt = await ReceiptAsync<LoyaltyClaimedCouponDto>(actor, business, request, operation, hash, ct);
        if (receipt is not null)
        {
            if (receipt.MembershipId != member.Id) throw Missing();
            await tx.CommitAsync(ct);
            return receipt;
        }

        if (await db.Set<LoyaltyCoupon>().AnyAsync(x => x.BusinessId == business &&
            x.CampaignId == campaignId && x.UserId == actor, ct))
            throw new ConflictException("Campaign already claimed.", "ALREADY_CLAIMED");
        if (!await db.Set<LoyaltyProgram>().AnyAsync(x => x.BusinessId == business && x.Id == target.ProgramId &&
            x.CurrentRuleVersionId != null && x.Status == LoyaltyProgramStatus.Active, ct))
            throw new ConflictException("Program is not active.", "PROGRAM_PAUSED");

        var campaign = await db.Set<LoyaltyCampaign>().FromSqlInterpolated(
            $"SELECT * FROM \"LoyaltyCampaigns\" WHERE \"BusinessId\" = {business} AND \"Id\" = {campaignId} FOR UPDATE")
            .AsNoTracking().SingleAsync(ct);
        var points = await CampaignPoints(campaign, ct);
        if (points.Length == 0 || (await ValidPoints(business, points, ct, locked: true)).Length != points.Length)
            throw Missing();
        try { await drinks.RequireActiveAsync(campaign.DrinkIds, ct); }
        catch (ValidationException)
        {
            // The assortment is server-owned; the member cannot repair an obsolete offer by editing the request.
            throw new ConflictException("Campaign assortment is unavailable.", "COUPON_UNAVAILABLE");
        }
        var now = Now;
        var coupon = campaign.CreateClaim(member, now);
        // Capacity belongs to the campaign, not its editable terms revision or a count of still-live coupons.
        var changed = await db.Set<LoyaltyCampaign>().Where(x => x.BusinessId == business && x.Id == campaignId &&
            x.IssuedCount < x.Limit).ExecuteUpdateAsync(set => set.SetProperty(x => x.IssuedCount, x => x.IssuedCount + 1), ct);
        if (changed != 1) throw new ConflictException("Campaign is full.", "CAMPAIGN_LIMIT_REACHED");

        var result = new LoyaltyClaimedCouponDto(coupon.Id, member.Id, campaignId, campaign.Name, campaign.Kind,
            coupon.DiscountPercent, coupon.DrinkIds, points, now, coupon.ExpiresAtUtc);
        db.Add(coupon);
        db.Add(new LoyaltyLedgerEntry(business, member.Id, actor, null, coupon.Id, null,
            LoyaltyLedgerKind.RewardIssued, 0, null, now));
        db.Add(new LoyaltyOperationReceipt(business, actor, request, operation, hash, JsonSerializer.Serialize(result, Json), now));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }
}
