using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Shops.Persistance.Loyalty;
public sealed partial class LoyaltyAccessStore
{
    private static void RequireIdentity(Guid actor, Guid request)
    {
        if (actor == Guid.Empty) throw new UnauthorizedException("Authentication required.");
        if (request == Guid.Empty) throw new ValidationException("Request id is required.");
    }
    private static void RequireOwner(LoyaltyBusiness business, Guid actor)
    {
        if (business.OwnerUserId != actor) throw new NotFoundException("Business not found.", "RESOURCE_NOT_FOUND");
    }
    private static Guid[] PointIds(Guid[]? ids)
    {
        if (ids is null || ids.Length is < 1 or > 50 || ids.Any(x => x == Guid.Empty) || ids.Distinct().Count() != ids.Length)
            throw new ValidationException("Select between one and fifty distinct points.");
        return ids.OrderBy(x => x).ToArray();
    }
    private static string Fingerprint(Guid recipient, Guid[] ids, DateTime expiry)
    {
        if (expiry.Kind != DateTimeKind.Utc) throw new ValidationException("UTC expiry required.");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { recipient, ids, expiry }))));
    }
    private LoyaltyInvitationDto Invitation(LoyaltyStaffInvitation invite, Guid[] ids, DateTime now) =>
        new(invite.BusinessId, invite.Id, invite.RecipientUserId, ids, invite.ExpiresAtUtc,
            !invite.AcceptedAtUtc.HasValue && !invite.CancelledAtUtc.HasValue && invite.ExpiresAtUtc > now ? tokens.Recover(invite.ProtectedToken) : null);
    private static LoyaltyGrantDto Grant(LoyaltyStaffGrant grant, Guid[] ids) =>
        new(grant.BusinessId, grant.Id, grant.UserId, ids, grant.Revision, grant.IsActive);
    private async Task CancelPendingAsync(Guid businessId, Guid recipient, DateTime now, CancellationToken ct)
    {
        var pending = await db.Set<LoyaltyStaffInvitation>().Where(x => x.BusinessId == businessId && x.RecipientUserId == recipient &&
            x.AcceptedAtUtc == null && x.CancelledAtUtc == null).ToArrayAsync(ct);
        foreach (var invite in pending) invite.Cancel(now);
    }
}
