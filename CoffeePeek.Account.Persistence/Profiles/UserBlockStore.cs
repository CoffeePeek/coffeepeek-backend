using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Contract.Dtos.Profiles;
using CoffeePeek.Contract.Dtos.PublicAddresses;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Account.Persistence.Profiles;

public sealed class UserBlockStore(AccountDbContext db, IOptions<MediaPublicUrlOptions> mediaOptions) : IUserBlockStore
{
    public async Task<AuthorBlockPageDto> ListAsync(Guid viewerId, int pageSize, string? cursor, CancellationToken ct)
    {
        if (pageSize is < 1 or > 100) throw new ValidationException("PageSize must be between 1 and 100.");
        var (expectedRevision, offset) = DecodeCursor(cursor);

        // Read the revision and page from the same PostgreSQL snapshot.
        await using var transaction = db.Database.IsNpgsql() && db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct) : null;
        var snapshot = await ReadSnapshotAsync(viewerId, Guid.Empty, ct);
        if (expectedRevision is not null && (expectedRevision != snapshot.Revision || offset >= snapshot.Count))
            throw InvalidCursor();

        var items = await ReadAuthorsAsync(viewerId, offset, pageSize, ct);
        if (transaction is not null) await transaction.CommitAsync(ct);

        var nextOffset = offset + items.Length;
        var next = nextOffset < snapshot.Count
            ? Convert.ToBase64String(Encoding.UTF8.GetBytes(FormattableString.Invariant($"{snapshot.Revision}:{nextOffset}"))) : null;
        return new(items, next, snapshot.Revision);
    }

    private static (string? Revision, int Offset) DecodeCursor(string? cursor)
    {
        if (cursor is null) return (null, 0);
        if (cursor.Length > 180) throw InvalidCursor();
        string[] parts;
        try { parts = Encoding.UTF8.GetString(Convert.FromBase64String(cursor)).Split(':'); }
        catch (FormatException) { throw InvalidCursor(); }
        if (parts.Length != 2 || parts[0].Length != 64 ||
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var offset) || offset < 1)
            throw InvalidCursor();
        return (parts[0], offset);
    }

    private static ValidationException InvalidCursor() => new("Block list changed. Reload from the first page.");

    public async Task<AuthorBlockStateDto> SetAsync(Guid viewerId, Guid publicAuthorId, bool blocked, CancellationToken ct)
    {
        var author = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.PublicAuthorId == publicAuthorId, ct);
        if (author is null) throw new NotFoundException("Author not found.");
        if (author.Id == viewerId) throw new ValidationException("You cannot block yourself.");
        if (!await db.Users.AnyAsync(u => u.Id == viewerId && !u.IsBlocked && !u.IsSoftDelete, ct))
            throw new NotFoundException("User not found.");
        // Removing a block remains possible after the author's account is deactivated.
        if (blocked && (author.IsBlocked || author.IsSoftDelete)) throw new NotFoundException("Author not found.");
        await ProfileRelationshipTransaction.RunAsync(db, viewerId, author.Id, async () =>
        {
            if (db.Database.IsNpgsql())
            {
                if (blocked)
                {
                    await db.Database.ExecuteSqlInterpolatedAsync($"""
                        INSERT INTO "UserBlocks" ("BlockerId", "BlockedId", "CreatedAtUtc")
                        VALUES ({viewerId}, {author.Id}, {DateTime.UtcNow})
                        ON CONFLICT ("BlockerId", "BlockedId") DO NOTHING
                        """, ct);
                    await db.Database.ExecuteSqlInterpolatedAsync($"""
                        DELETE FROM "UserFollows"
                        WHERE ("FollowerId" = {viewerId} AND "FollowedId" = {author.Id})
                           OR ("FollowerId" = {author.Id} AND "FollowedId" = {viewerId})
                        """, ct);
                }
                else await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM \"UserBlocks\" WHERE \"BlockerId\" = {viewerId} AND \"BlockedId\" = {author.Id}", ct);
            }
            else
            {
                var existing = await db.UserBlocks.FindAsync([viewerId, author.Id], ct);
                if (blocked && existing is null) db.UserBlocks.Add(new UserBlock(viewerId, author.Id));
                if (!blocked && existing is not null) db.UserBlocks.Remove(existing);
                if (blocked) db.UserFollows.RemoveRange(await db.UserFollows.Where(f =>
                    (f.FollowerId == viewerId && f.FollowedId == author.Id) ||
                    (f.FollowerId == author.Id && f.FollowedId == viewerId)).ToArrayAsync(ct));
                await db.SaveChangesAsync(ct);
            }
        }, ct);
        var snapshot = await ReadSnapshotAsync(viewerId, publicAuthorId, ct);
        return new(publicAuthorId, snapshot.ContainsAuthor, snapshot.Revision);
    }

    public Task<Guid[]> ExcludedUserIdsAsync(Guid viewerId, CancellationToken ct) => db.UserBlocks.AsNoTracking()
        .Where(b => b.BlockerId == viewerId || b.BlockedId == viewerId)
        .Select(b => b.BlockerId == viewerId ? b.BlockedId : b.BlockerId).Distinct().ToArrayAsync(ct);

    public async Task<BlockedAuthorDto?> FindOutgoingAsync(Guid viewerId, Guid targetUserId, CancellationToken ct)
    {
        return (await ReadAuthorsAsync(viewerId, 0, 1, ct, targetUserId)).SingleOrDefault();
    }

    private async Task<UserBlockSnapshot> ReadSnapshotAsync(Guid viewerId, Guid authorId, CancellationToken ct)
    {
        if (db.Database.IsNpgsql())
        {
            // Keep issued cursors valid. The constant is the .NET tick count at the Unix epoch.
            return await db.Database.SqlQuery<UserBlockSnapshot>($"""
                SELECT upper(encode(sha256(convert_to(coalesce(string_agg(
                           replace(u."PublicAuthorId"::text, '-', '') || ':' ||
                           (621355968000000000 + (extract(epoch from b."CreatedAtUtc") * 10000000)::bigint)::text,
                           ';' ORDER BY b."CreatedAtUtc" DESC, u."PublicAuthorId"), ''), 'UTF8')), 'hex')) AS "Revision",
                       count(*)::int AS "Count",
                       coalesce(bool_or(u."PublicAuthorId" = {authorId}), false) AS "ContainsAuthor"
                FROM "UserBlocks" b
                JOIN "Users" u ON u."Id" = b."BlockedId"
                WHERE b."BlockerId" = {viewerId}
                """).SingleAsync(ct);
        }

        var identities = await db.UserBlocks.AsNoTracking().Where(b => b.BlockerId == viewerId)
            .Join(db.Users.AsNoTracking(), b => b.BlockedId, u => u.Id, (b, u) => new { u.PublicAuthorId, b.CreatedAtUtc })
            .OrderByDescending(x => x.CreatedAtUtc).ThenBy(x => x.PublicAuthorId).ToArrayAsync(ct);
        var content = string.Join(";", identities.Select(x => FormattableString.Invariant($"{x.PublicAuthorId:N}:{x.CreatedAtUtc.Ticks}")));
        var revision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
        return new(revision, identities.Length, identities.Any(x => x.PublicAuthorId == authorId));
    }

    private async Task<BlockedAuthorDto[]> ReadAuthorsAsync(Guid viewerId, int offset, int limit, CancellationToken ct,
        Guid? targetUserId = null)
    {
        var blocks = db.UserBlocks.AsNoTracking().Where(b => b.BlockerId == viewerId);
        if (targetUserId.HasValue) blocks = blocks.Where(b => b.BlockedId == targetUserId.Value);
        var rows = await blocks.Join(db.Users.AsNoTracking(), b => b.BlockedId, u => u.Id, (b, u) => new
            {
                u.PublicAuthorId, u.Username, u.PublicSlug, u.SlugRevision, u.IsSoftDelete, u.IsBlocked,
                b.CreatedAtUtc, StorageKey = u.PhotoMetadata != null ? u.PhotoMetadata.StorageKey : null
            }).OrderByDescending(x => x.CreatedAtUtc).ThenBy(x => x.PublicAuthorId)
            .Skip(offset).Take(limit).ToArrayAsync(ct);
        var media = mediaOptions.Value;
        return rows.Select(x => new BlockedAuthorDto(x.PublicAuthorId,
            x.IsSoftDelete ? "Недоступный автор" : x.Username.Value,
            x.IsSoftDelete || x.IsBlocked ? null : MediaStorageUrlBuilder.BuildPublicUrl(media.PublicEndpoint, media.AvatarBucketName, x.StorageKey),
            x.PublicSlug is null || x.IsSoftDelete || x.IsBlocked ? null : new PublicAddressDto(x.PublicSlug, "/users/" + x.PublicSlug, x.SlugRevision),
            x.CreatedAtUtc)).ToArray();
    }
}
