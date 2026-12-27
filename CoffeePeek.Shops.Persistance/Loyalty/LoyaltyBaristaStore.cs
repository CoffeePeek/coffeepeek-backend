using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Abstractions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Persistance.Loyalty;

/// <summary>The owner invites a barista by username; the barista accepts it signed in, so no code changes hands.</summary>
public sealed class LoyaltyBaristaStore(ShopsDbContext db, LoyaltyProgramStore programs, ILoyaltyShopAccess shops,
    ILoyaltyShopDirectory directory, IProfileAddressLookup profiles, ILoyaltyInvitationTokens tokens, TimeProvider clock)
    : ILoyaltyBaristaStore
{
    private const int MaxBaristas = 50;
    private const int MaxUserNameLength = 30;
    private static readonly TimeSpan InvitationLifetime = TimeSpan.FromDays(7);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private static NotFoundException Missing() => new("Loyalty resource not found.", "RESOURCE_NOT_FOUND");
    private static ConflictException Unavailable() => new("Invitation is no longer available.", "INVITATION_UNAVAILABLE");

    public async Task<LoyaltyBaristaDto[]> ListAsync(GetLoyaltyBaristasQuery query, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var point = await OwnedPointAsync(query.ActorId, query.ShopId, ct);
        var current = await CurrentAsync(point, ct);
        await tx.CommitAsync(ct);
        return await DescribeAsync(current, ct);
    }

    public async Task<LoyaltyBaristaDto> AddAsync(AddLoyaltyBaristaCommand command, CancellationToken ct)
    {
        var name = command.UserName?.Trim().TrimStart('@') ?? "";
        if (name.Length is 0 or > MaxUserNameLength) throw new ValidationException("Give the barista's username.", "INVALID_REQUEST");
        // Only an owner may look people up, and the lookup must not hold the café's lock.
        if (command.ActorId == Guid.Empty || (await shops.ReadAsync(command.ActorId, [command.ShopId], false, ct)).Length != 1) throw Missing();
        var user = (await profiles.FindByUsernameAsync(name, ct))?.Address.EntityId
            ?? throw new NotFoundException("No user with this username.", "USER_NOT_FOUND");
        if (user == command.ActorId) throw new ValidationException("The owner already has access.", "OWN_ACCOUNT");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LoyaltyPersonLock.LockAsync(db, ct, command.ActorId, user);
        var point = await OwnedPointAsync(command.ActorId, command.ShopId, ct);
        var current = await CurrentAsync(point, ct);
        var known = current.SingleOrDefault(x => x.Invitation.RecipientUserId == user);
        if (known is null or { Status: LoyaltyBaristaStatus.Expired })
        {
            if (known is null && current.Length >= MaxBaristas)
                throw new ConflictException("Too many baristas for one café.", "TOO_MANY_BARISTAS");
            known?.Invitation.Cancel(Now);
            known = new(Invite(point, command.ActorId, user), null, LoyaltyBaristaStatus.Invited);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return (await DescribeAsync([known], ct)).Single();
    }

    /// <summary>One id covers the invitation and the access, so accepting at the same moment cannot outrun the removal.</summary>
    public async Task<LoyaltyBaristaDto[]> RemoveAsync(RemoveLoyaltyBaristaCommand command, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LoyaltyPersonLock.LockAsync(db, ct, command.ActorId);
        var point = await OwnedPointAsync(command.ActorId, command.ShopId, ct);
        var current = await CurrentAsync(point, ct);
        if (current.SingleOrDefault(x => x.Invitation.Id == command.BaristaId) is { } removed)
        {
            if (removed.Grant is { } grant) grant.Revoke(command.ActorId, Guid.NewGuid(), grant.Revision, Now);
            else removed.Invitation.Cancel(Now);
            await db.SaveChangesAsync(ct);
        }
        else if (!await db.Set<LoyaltyStaffInvitation>().AnyAsync(x => x.BusinessId == point.BusinessId && x.Id == command.BaristaId, ct))
            throw Missing();
        await tx.CommitAsync(ct);
        return await DescribeAsync([.. current.Where(x => x.Invitation.Id != command.BaristaId)], ct);
    }

    public async Task<LoyaltyWorkInvitationDto[]> InvitationsAsync(GetLoyaltyWorkInvitationsQuery query, CancellationToken ct)
    {
        if (query.ActorId == Guid.Empty) throw new UnauthorizedException("Authentication required.", "AUTH_REQUIRED");
        var now = Now;
        var waiting = await (from i in db.Set<LoyaltyStaffInvitation>().AsNoTracking()
                join s in db.Set<LoyaltyInvitationPoint>() on new { i.BusinessId, i.Id } equals new { s.BusinessId, Id = s.InvitationId }
                join p in db.Set<LoyaltyPoint>() on new { s.BusinessId, Id = s.PointId } equals new { p.BusinessId, p.Id }
                where i.RecipientUserId == query.ActorId && i.AcceptedAtUtc == null && i.CancelledAtUtc == null && i.ExpiresAtUtc > now
                orderby i.CreatedAtUtc descending, i.Id
                select new { i.Id, i.BusinessId, i.ExpiresAtUtc, PointId = p.Id, p.ShopId }).Take(MaxBaristas).ToArrayAsync(ct);
        var result = new List<LoyaltyWorkInvitationDto>();
        foreach (var item in waiting)
            // A café that changed hands or was hidden no longer invites anyone.
            if ((await programs.ValidPoints(item.BusinessId, [item.PointId], ct)).Length == 1 &&
                (await directory.ReadPublicAsync([item.ShopId], ct)).SingleOrDefault() is { } shop)
                result.Add(new(item.Id, shop.ShopId, shop.Name, item.ExpiresAtUtc));
        return [.. result];
    }

    public async Task<LoyaltyWorkInvitationDto[]> AnswerAsync(AnswerLoyaltyWorkInvitationCommand command, CancellationToken ct)
    {
        var actor = command.ActorId;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LoyaltyPersonLock.LockAsync(db, ct, actor);
        var businessId = await db.Set<LoyaltyStaffInvitation>().Where(x => x.Id == command.InvitationId && x.RecipientUserId == actor)
            .Select(x => (Guid?)x.BusinessId).SingleOrDefaultAsync(ct) ?? throw Missing();
        await programs.BusinessAsync(businessId, ct);
        var invitation = await db.Set<LoyaltyStaffInvitation>().SingleAsync(x => x.BusinessId == businessId && x.Id == command.InvitationId, ct);
        if (command.Accept) await AcceptAsync(invitation, ct);
        else if (invitation.AcceptedAtUtc.HasValue) throw Unavailable();
        else invitation.Cancel(Now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await InvitationsAsync(new(actor), ct);
    }

    private async Task AcceptAsync(LoyaltyStaffInvitation invitation, CancellationToken ct)
    {
        Guid business = invitation.BusinessId, user = invitation.RecipientUserId;
        var points = await db.Set<LoyaltyInvitationPoint>().Where(x => x.BusinessId == business && x.InvitationId == invitation.Id)
            .Select(x => x.PointId).ToArrayAsync(ct);
        if ((await programs.ValidPoints(business, points, ct, locked: true)).Length != points.Length) throw Unavailable();
        var active = await db.Set<LoyaltyStaffGrant>().AsNoTracking().SingleOrDefaultAsync(x => x.BusinessId == business && x.UserId == user && x.IsActive, ct);
        if (active?.InvitationId == invitation.Id) return; // A repeated tap.
        if (active is not null || invitation.AcceptedAtUtc.HasValue || invitation.CancelledAtUtc.HasValue || invitation.ExpiresAtUtc <= Now) throw Unavailable();
        invitation.Accept(user, Guid.NewGuid(), Now);
        var grant = new LoyaltyStaffGrant(business, invitation.Id, user, Now);
        db.Add(grant);
        db.AddRange(points.Select(x => new LoyaltyGrantPoint(business, grant.Id, x)));
    }

    private LoyaltyStaffInvitation Invite(LoyaltyPoint point, Guid owner, Guid user)
    {
        // The table still requires a code; it is never shown, because only the invited account can accept.
        var secret = tokens.Issue();
        var now = Now; // Read once: a second, later reading would make the invitation longer than allowed.
        var invitation = new LoyaltyStaffInvitation(point.BusinessId, user, owner, Guid.NewGuid(),
            LoyaltyProgramStore.Hash(new { user, point.Id }), secret.Hash, secret.ProtectedToken, now, now.Add(InvitationLifetime));
        db.Add(invitation);
        db.Add(new LoyaltyInvitationPoint(point.BusinessId, invitation.Id, point.Id));
        return invitation;
    }

    /// <summary>Locks the café's loyalty row, so invitations, answers and removals run one after another.</summary>
    private async Task<LoyaltyPoint> OwnedPointAsync(Guid actor, Guid shop, CancellationToken ct)
    {
        var point = await db.Set<LoyaltyPoint>().AsNoTracking().SingleOrDefaultAsync(x => x.ShopId == shop && x.IsActive, ct) ?? throw Missing();
        await programs.OwnerAsync(actor, point.BusinessId, ct);
        if (await db.Set<LoyaltyPoint>().CountAsync(x => x.BusinessId == point.BusinessId && x.IsActive, ct) != 1)
            throw new ConflictException("The café belongs to a shared program.", "SHARED_PROGRAM");
        return point;
    }

    private async Task<Barista[]> CurrentAsync(LoyaltyPoint point, CancellationToken ct)
    {
        var grants = await db.Set<LoyaltyStaffGrant>().Where(x => x.BusinessId == point.BusinessId && x.IsActive).ToDictionaryAsync(x => x.InvitationId, ct);
        var accepted = grants.Keys.ToArray();
        var invitations = await db.Set<LoyaltyStaffInvitation>().Where(x => x.BusinessId == point.BusinessId &&
            (accepted.Contains(x.Id) || x.AcceptedAtUtc == null && x.CancelledAtUtc == null)).OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id).ToArrayAsync(ct);
        var now = Now;
        return [.. invitations.Select(x => new Barista(x, grants.GetValueOrDefault(x.Id), grants.ContainsKey(x.Id) ? LoyaltyBaristaStatus.Active
            : x.ExpiresAtUtc <= now ? LoyaltyBaristaStatus.Expired : LoyaltyBaristaStatus.Invited))];
    }

    private async Task<LoyaltyBaristaDto[]> DescribeAsync(Barista[] items, CancellationToken ct)
    {
        if (items.Length == 0) return [];
        var people = (await profiles.GetProfilesByIdsAsync([.. items.Select(x => x.Invitation.RecipientUserId)], ct)).ToDictionary(x => x.Address.EntityId);
        return [.. items.Select(x =>
        {
            var person = people.GetValueOrDefault(x.Invitation.RecipientUserId);
            return new LoyaltyBaristaDto(x.Invitation.Id, person?.UserName ?? person?.Address.Slug, person?.Address.CanonicalPath, person?.AvatarUrl,
                x.Status, x.Grant?.CreatedAtUtc ?? x.Invitation.CreatedAtUtc, x.Grant is null ? x.Invitation.ExpiresAtUtc : null);
        })];
    }

    private sealed record Barista(LoyaltyStaffInvitation Invitation, LoyaltyStaffGrant? Grant, LoyaltyBaristaStatus Status);
}
