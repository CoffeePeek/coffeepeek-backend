using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Loyalty;

public sealed class LoyaltyPrivacyStore(ShopsDbContext db, TimeProvider clock) : ILoyaltyPrivacyStore
{
    public async Task ForgetPersonAsync(Guid userId, CancellationToken ct)
    {
        await LoyaltyPersonLock.LockForAccountDeletionAsync(db, userId, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        // Foreign keys repeat the person's id, so each group changes in one statement. Every card gets its own
        // random id: two cafés must not be able to tell that their cards had the same guest.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            WITH cards AS (
                UPDATE "LoyaltyMemberships" SET "UserId" = gen_random_uuid() WHERE "UserId" = {userId}
                RETURNING "BusinessId", "Id", "UserId"),
            coupons AS (
                UPDATE "LoyaltyCoupons" c SET "UserId" = cards."UserId" FROM cards
                WHERE c."BusinessId" = cards."BusinessId" AND c."MembershipId" = cards."Id")
            UPDATE "LoyaltyPresentations" p SET "UserId" = cards."UserId" FROM cards
            WHERE p."BusinessId" = cards."BusinessId" AND p."MembershipId" = cards."Id"
            """, ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            WITH people AS (
                UPDATE "LoyaltyStaffInvitations" SET "RecipientUserId" = gen_random_uuid(), "ProtectedToken" = '',
                    "CancelledAtUtc" = CASE WHEN "AcceptedAtUtc" IS NULL THEN COALESCE("CancelledAtUtc", {now}) ELSE "CancelledAtUtc" END
                WHERE "RecipientUserId" = {userId}
                RETURNING "BusinessId", "Id", "RecipientUserId")
            UPDATE "LoyaltyStaffGrants" g SET "UserId" = people."RecipientUserId",
                "Revision" = CASE WHEN "IsActive" THEN "Revision" + 1 ELSE "Revision" END, "IsActive" = false,
                "RevokedAtUtc" = COALESCE("RevokedAtUtc", {now}),
                "RevokedByUserId" = COALESCE("RevokedByUserId", people."RecipientUserId"),
                "RevokeRequestId" = COALESCE("RevokeRequestId", gen_random_uuid())
            FROM people WHERE g."BusinessId" = people."BusinessId" AND g."InvitationId" = people."Id"
            """, ct);
        // The person may also be the owner who invited baristas and took their access away.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE "LoyaltyStaffInvitations" SET "CreatorUserId" = gen_random_uuid() WHERE "CreatorUserId" = {userId}""", ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE "LoyaltyStaffGrants" SET "RevokedByUserId" = gen_random_uuid() WHERE "RevokedByUserId" = {userId}""", ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE "LoyaltyVisits" SET "ShownByUserId" = gen_random_uuid() WHERE "ShownByUserId" = {userId}""", ct);
        await db.Set<LoyaltyOperationReceipt>().Where(x => x.ActorId == userId).ExecuteDeleteAsync(ct);
    }
}
