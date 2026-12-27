using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Abstractions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Shops.Persistance.Loyalty;

public sealed partial class LoyaltyAccessStore(ShopsDbContext db, ILoyaltyShopAccess shops,
    ILoyaltyInvitationTokens tokens, IUserExistenceLookup users, TimeProvider clock) : ILoyaltyAccessStore, ILoyaltyWorkAuthorization
{
    public async Task<LoyaltyInvitationDto> InviteAsync(InviteLoyaltyStaffCommand command, CancellationToken ct)
    {
        RequireIdentity(command.ActorId, command.RequestId);
        var ids = PointIds(command.PointIds);
        var now = clock.GetUtcNow().UtcDateTime;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LoyaltyPersonLock.LockAsync(db, ct, command.ActorId, command.RecipientUserId);
        var business = await LockBusinessAsync(command.BusinessId, ct);
        RequireOwner(business, command.ActorId);
        await RequireScopeAsync(business, ids, true, ct);
        var fingerprint = Fingerprint(command.RecipientUserId, ids, command.ExpiresAtUtc);
        var existing = await db.Set<LoyaltyStaffInvitation>().SingleOrDefaultAsync(x => x.BusinessId == business.Id &&
            x.CreatorUserId == command.ActorId && x.RequestId == command.RequestId, ct);
        if (existing is not null)
        {
            if (existing.Fingerprint != fingerprint) throw new ConflictException("Request id was reused with different input.", "IDEMPOTENCY_CONFLICT");
            var replay = Invitation(existing, ids, now);
            await tx.CommitAsync(ct);
            return replay;
        }
        if (command.RecipientUserId == command.ActorId || command.RecipientUserId == Guid.Empty)
            throw new ValidationException("A different recipient account is required.");
        if (await db.Set<LoyaltyStaffGrant>().AnyAsync(x => x.BusinessId == business.Id && x.UserId == command.RecipientUserId && x.IsActive, ct))
            throw new ConflictException("Revoke the current grant before changing its scope.");
        if (!await users.ExistsAsync(command.RecipientUserId, ct))
            throw new ConflictException("Recipient account could not be confirmed.");
        await CancelPendingAsync(business.Id, command.RecipientUserId, now, ct);
        var secret = tokens.Issue();
        var invite = new LoyaltyStaffInvitation(business.Id, command.RecipientUserId, command.ActorId, command.RequestId,
            fingerprint, secret.Hash, secret.ProtectedToken, now, command.ExpiresAtUtc);
        db.Add(invite);
        db.AddRange(ids.Select(id => new LoyaltyInvitationPoint(business.Id, invite.Id, id)));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Invitation(invite, ids, now);
    }

    public async Task<LoyaltyGrantDto> AcceptAsync(AcceptLoyaltyInvitationCommand command, CancellationToken ct)
    {
        RequireIdentity(command.ActorId, command.RequestId);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LoyaltyPersonLock.LockAsync(db, ct, command.ActorId);
        var business = await LockBusinessAsync(command.BusinessId, ct);
        var invite = await db.Set<LoyaltyStaffInvitation>().SingleOrDefaultAsync(x =>
            x.BusinessId == business.Id && x.Id == command.InvitationId && x.RecipientUserId == command.ActorId, ct)
            ?? throw new NotFoundException("Invitation not found.", "RESOURCE_NOT_FOUND");
        if (!tokens.Matches(command.OneTimeToken, invite.TokenHash)) throw new NotFoundException("Invitation not found.", "RESOURCE_NOT_FOUND");
        var ids = await db.Set<LoyaltyInvitationPoint>().Where(x => x.BusinessId == business.Id && x.InvitationId == invite.Id)
            .Select(x => x.PointId).OrderBy(x => x).ToArrayAsync(ct);
        await RequireScopeAsync(business, ids, true, ct);
        if (await db.Set<LoyaltyStaffInvitation>().AnyAsync(x => x.BusinessId == business.Id &&
            x.RecipientUserId == command.ActorId && x.AcceptRequestId == command.RequestId && x.Id != invite.Id, ct))
            throw new ConflictException("Request id was reused with different input.", "IDEMPOTENCY_CONFLICT");
        var grant = await db.Set<LoyaltyStaffGrant>().SingleOrDefaultAsync(x => x.BusinessId == business.Id && x.InvitationId == invite.Id, ct);
        if (grant is not null)
        {
            if (!grant.IsActive) throw new ForbiddenException("Work access changed.", "WORK_ACCESS_REVOKED");
            if (invite.AcceptRequestId != command.RequestId) throw new ConflictException("Invitation already accepted.");
        }
        else
        {
            if (await db.Set<LoyaltyStaffGrant>().AnyAsync(x => x.BusinessId == business.Id && x.UserId == command.ActorId && x.IsActive, ct))
                throw new ConflictException("An active grant already exists.");
            invite.Accept(command.ActorId, command.RequestId, clock.GetUtcNow().UtcDateTime);
            grant = new LoyaltyStaffGrant(business.Id, invite.Id, command.ActorId, clock.GetUtcNow().UtcDateTime);
            db.Add(grant);
            db.AddRange(ids.Select(id => new LoyaltyGrantPoint(business.Id, grant.Id, id)));
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return Grant(grant, ids);
    }

    public async Task<LoyaltyGrantDto> RevokeAsync(RevokeLoyaltyGrantCommand command, CancellationToken ct)
    {
        RequireIdentity(command.ActorId, command.RequestId);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LoyaltyPersonLock.LockAsync(db, ct, command.ActorId);
        var business = await LockBusinessAsync(command.BusinessId, ct);
        RequireOwner(business, command.ActorId);
        if (await db.Set<LoyaltyStaffGrant>().AnyAsync(x => x.BusinessId == business.Id &&
            x.RevokedByUserId == command.ActorId && x.RevokeRequestId == command.RequestId && x.Id != command.GrantId, ct))
            throw new ConflictException("Request id was reused with different input.", "IDEMPOTENCY_CONFLICT");
        var grant = await db.Set<LoyaltyStaffGrant>().SingleOrDefaultAsync(x => x.BusinessId == business.Id && x.Id == command.GrantId, ct)
            ?? throw new NotFoundException("Grant not found.");
        var ids = await GrantPointsAsync(grant, ct);
        // A former owner cannot administer even an old grant after a point transfer.
        await RequireScopeAsync(business, ids, true, ct);
        if (grant.IsActive) grant.Revoke(command.ActorId, command.RequestId, command.ExpectedRevision, clock.GetUtcNow().UtcDateTime);
        else if (grant.RevokeRequestId != command.RequestId || command.ExpectedRevision != grant.Revision - 1)
            throw new ConflictException("Grant revision changed.");
        await CancelPendingAsync(business.Id, grant.UserId, clock.GetUtcNow().UtcDateTime, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Grant(grant, ids);
    }
}
