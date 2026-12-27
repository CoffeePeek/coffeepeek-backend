using System.Security.Cryptography;
using System.Text;
using CoffeePeek.Account.Domain.Entities.Notifications;
using CoffeePeek.Account.Persistence.Profiles;
using CoffeePeek.Contract.Dtos.Notifications;
using CoffeePeek.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Persistence.Notifications;

public sealed partial class PushNotificationStore
{
    public async Task<NotificationAudienceDto> GetBroadcastAudienceAsync(CancellationToken ct)
    {
        var users = db.Users.Where(x => !x.IsBlocked && !x.IsSoftDelete);
        var pushUsers = users.Where(x => db.PushDevices.Any(d => d.UserId == x.Id)
            && !db.NotificationPreferences.Any(p => p.UserId == x.Id && (!p.PushEnabled || !p.Custom)));
        return new(await users.CountAsync(ct), await pushUsers.CountAsync(ct));
    }

    public async Task<NotificationBroadcastDto> EnqueueBroadcastAsync(
        Guid id, Guid adminId, string title, string body, CancellationToken ct)
    {
        title = title.Trim();
        body = body.Trim();
        if (id == Guid.Empty || adminId == Guid.Empty || title.Length is < 1 or > 120 || body.Length is < 1 or > 500)
            throw new ValidationException("A broadcast ID, title and message are required.");

        NotificationBroadcast? broadcast = null;
        await LockedAsync(id, async () =>
        {
            broadcast = await db.NotificationBroadcasts.FindAsync([id], ct);
            if (broadcast is not null)
            {
                if (broadcast.Title != title || broadcast.Body != body || broadcast.CreatedByUserId != adminId)
                    throw new ConflictException("Broadcast ID was already used with different content.");
                return;
            }

            var now = Now;
            broadcast = new NotificationBroadcast
            {
                Id = id, CreatedByUserId = adminId, Title = title, Body = body,
                CreatedAtUtc = now, ExpiresAtUtc = now.AddDays(1),
                TotalUsers = await db.Users.CountAsync(x => !x.IsBlocked && !x.IsSoftDelete && x.CreatedAtUtc <= now, ct)
            };
            db.NotificationBroadcasts.Add(broadcast);
            await db.SaveChangesAsync(ct);
        }, ct);
        return BroadcastDto(broadcast!);
    }

    public async Task<IReadOnlyList<NotificationBroadcastDto>> GetBroadcastsAsync(CancellationToken ct) =>
        (await db.NotificationBroadcasts.AsNoTracking().OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id).Take(20).ToArrayAsync(ct)).Select(BroadcastDto).ToArray();

    public async Task<bool> QueueBroadcastBatchAsync(CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var id = await db.NotificationBroadcasts.Where(x => x.CompletedAtUtc == null)
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        if (id is null) return false;
        var processed = false;
        await LockedAsync(id.Value, async () =>
        {
            var broadcast = await db.NotificationBroadcasts.SingleAsync(x => x.Id == id, ct);
            if (broadcast.CompletedAtUtc is not null) return;
            processed = true;
            var recipients = db.Users.AsNoTracking().Where(x => !x.IsBlocked && !x.IsSoftDelete
                && x.CreatedAtUtc <= broadcast.CreatedAtUtc);
            if (broadcast.AfterUserId is { } after)
                recipients = recipients.Where(x => x.Id.CompareTo(after) > 0);
            var users = Now >= broadcast.ExpiresAtUtc ? []
                : await recipients.OrderBy(x => x.Id).Select(x => x.Id).Take(200).ToArrayAsync(ct);
            await QueueRecipientsAsync(broadcast, users, ct);
            if (users.Length < 200)
                broadcast.CompletedAtUtc = Now;
            if (users.Length > 0)
                broadcast.AfterUserId = users[^1];
            // Cursor, inbox entries and push queue commit as one transaction.
            await db.SaveChangesAsync(ct);
        }, ct);
        return processed;
    }

    private async Task QueueRecipientsAsync(NotificationBroadcast broadcast, Guid[] users, CancellationToken ct)
    {
        if (users.Length == 0) return;
        // Everything below is read after the locks, so blocks, settings and devices cannot change until the commit.
        await ProfileRelationshipTransaction.LockUsersAsync(db, users, ct);
        var notifications = users.Select(userId => new PushNotification
        {
            // Stable across a worker restart or an ambiguous transaction commit.
            Id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"broadcast:{broadcast.Id:N}:{userId:N}")).AsSpan(0, 16)),
            UserId = userId, CreatedByUserId = broadcast.CreatedByUserId,
            Category = PushNotificationCategory.Custom, Title = broadcast.Title, Body = broadcast.Body,
            CreatedAtUtc = Now, ExpiresAtUtc = broadcast.ExpiresAtUtc
        }).ToArray();
        var ids = notifications.Select(n => n.Id).ToArray();
        var active = await db.Users.Where(x => users.Contains(x.Id) && !x.IsBlocked && !x.IsSoftDelete).Select(x => x.Id).ToHashSetAsync(ct);
        var existing = await db.PushNotifications.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var preferences = await db.NotificationPreferences.AsNoTracking().Where(x => users.Contains(x.UserId)).ToDictionaryAsync(x => x.UserId, ct);
        var devices = (await db.PushDevices.AsNoTracking().Where(x => users.Contains(x.UserId)).ToArrayAsync(ct)).ToLookup(x => x.UserId);
        foreach (var notification in notifications.Where(n => active.Contains(n.UserId)))
        {
            if (existing.TryGetValue(notification.Id, out var queued)) EnsureSame(queued, notification);
            else Queue(notification, preferences.GetValueOrDefault(notification.UserId), devices[notification.UserId]);
            broadcast.QueuedUsers++;
        }
    }

    private static NotificationBroadcastDto BroadcastDto(NotificationBroadcast row) =>
        new(row.Id, row.Title, row.Body, row.CreatedAtUtc, row.ExpiresAtUtc,
            row.CompletedAtUtc, row.TotalUsers, row.QueuedUsers);
}
