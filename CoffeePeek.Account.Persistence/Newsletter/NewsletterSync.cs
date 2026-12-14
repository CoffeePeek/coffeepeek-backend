using CoffeePeek.Account.Application.Features.Newsletter;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Persistence.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CoffeePeek.Account.Persistence.Newsletter;

public sealed class NewsletterSync(AccountDbContext db, INewsletterContacts contacts,
    TimeProvider time, ILogger<NewsletterSync> log) : INewsletterSync
{
    private IQueryable<User> Eligible => db.Users.AsNoTracking().Where(u =>
        !u.IsBlocked && !u.IsSoftDelete && u.NewsletterOptIn == true && u.Credentials.EmailConfirmed &&
        u.NewsletterPreferenceRevision != null && u.NewsletterPreferenceUpdatedAtUtc != null);

    // Poll current state, not an old "subscribe" command. Keep the provider ID durable
    // BEFORE adding membership: even an indeterminate HTTP response is now reversible.
    public async Task<bool> ProcessOneAsync(Guid segmentId, CancellationToken ct)
    {
        if (segmentId == Guid.Empty) throw new ArgumentException("Missing newsletter segment.");
        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        if (tx != null && !await db.Database.SqlQueryRaw<bool>(
                """SELECT pg_try_advisory_xact_lock(7402100402) AS "Value" """).SingleAsync(ct))
            return false;

        var now = time.GetUtcNow().UtcDateTime;
        var eligible = Eligible;
        var rows = db.NewsletterMemberships;
        // An opt-out, block, address change or deletion preempts backoff on a failed add.
        var obsolete = await rows.Where(r => !r.Removing && (r.SegmentId != segmentId ||
            !eligible.Any(u => u.Id == r.AccountId && u.NewsletterPreferenceRevision == r.Revision)))
            .AsTracking().OrderBy(r => r.NextAttemptUtc).FirstOrDefaultAsync(ct);
        var row = obsolete ?? await rows.Where(r => r.NextAttemptUtc <= now)
            .OrderByDescending(r => r.Removing).ThenBy(r => r.NextAttemptUtc).FirstOrDefaultAsync(ct);
        if (row is null)
        {
            var next = await eligible.Where(u => !rows.Any(r => r.AccountId == u.Id))
                .OrderBy(u => u.NewsletterPreferenceUpdatedAtUtc)
                .Select(u => new { u.Id, u.NewsletterPreferenceRevision }).FirstOrDefaultAsync(ct);
            if (next is null) return false;
            row = new NewsletterMembership
            {
                AccountId = next.Id, Revision = next.NewsletterPreferenceRevision!.Value,
                SegmentId = segmentId, NextAttemptUtc = now
            };
            rows.Add(row);
        }
        // A successful first DELETE arms a delayed, durable second pass. A failure
        // during either step must be followed by two successful DELETEs again.
        var finalCleanup = row.Removing && row.Failures == 0;
        if (obsolete is not null) row.Removing = true;
        try
        {
            if (finalCleanup) await RemoveAsync(row, ct, finalCleanup: true);
            else await ReconcileAsync(row, now, ct);
            row.Failures = 0;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or System.Text.Json.JsonException
                                  || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            row.Failures = Math.Min(10, row.Failures + 1);
            row.NextAttemptUtc = now.AddSeconds(Math.Min(3600, 5 << row.Failures));
            // No URI, headers, response body, email or exception payload in logs.
            log.LogWarning("Newsletter provider unavailable ({Type}); attempt {Attempt}", ex.GetType().Name, row.Failures);
        }
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return true;
    }

    private async Task ReconcileAsync(NewsletterMembership row, DateTime now, CancellationToken ct)
    {
        var current = Eligible.Where(u => u.Id == row.AccountId && u.NewsletterPreferenceRevision == row.Revision);
        var email = row.Removing ? null : await current.Select(u => u.Credentials.Email).SingleOrDefaultAsync(ct);
        if (email is null)
        {
            await RemoveAsync(row, ct);
            return;
        }

        if (row.ContactId is null)
        {
            var id = await contacts.FindAsync(email.Value, ct);
            if (id is null)
            {
                if (!await current.AnyAsync(u => u.Credentials.Email == email, ct))
                {
                    db.NewsletterMemberships.Remove(row);
                    return;
                }
                id = await contacts.CreateAsync(email.Value, ct);
            }
            // Re-used address: wait for the old owner's cleanup to finish.
            if (!await db.NewsletterMemberships.AnyAsync(r => r.ContactId == id, ct)) row.ContactId = id;
            row.NextAttemptUtc = row.ContactId is null ? now.AddMinutes(1) : now;
            return;
        }

        var contact = row.ContactId.Value;
        if (!await contacts.IsDeliverableAsync(contact, email.Value, ct))
        {
            // Suppression always wins. Never PATCH unsubscribed=false, even on a retry.
            await ApplyOptOutAsync(row, email.Value, null, ct);
            row.NextAttemptUtc = now;
            return;
        }

        if (!row.Active)
        {
            // A preference can change during the provider GET.
            if (!await current.AnyAsync(u => u.Credentials.Email == email, ct))
            {
                await RemoveAsync(row, ct);
                return;
            }
            await contacts.SetMembershipAsync(contact, row.SegmentId, true, ct);
            if (!await current.AnyAsync(u => u.Credentials.Email == email, ct))
            {
                await RemoveAsync(row, ct);
                return;
            }
            row.Active = true;
        }
        // Detect a missed opt-out webhook; never periodically re-add a membership.
        row.NextAttemptUtc = now.AddHours(24);
    }

    private async Task RemoveAsync(NewsletterMembership row, CancellationToken ct, bool finalCleanup = false)
    {
        row.Removing = true;
        if (row.ContactId is Guid id)
        {
            await contacts.SetMembershipAsync(id, row.SegmentId, false, ct);
            // A timed-out POST may land after DELETE's 404. Keep only the IDs, block
            // reuse, and repeat removal once the provider has had time to settle.
            if (!finalCleanup)
            {
                row.Active = false;
                row.NextAttemptUtc = time.GetUtcNow().UtcDateTime.AddMinutes(15);
                return;
            }
        }
        db.NewsletterMemberships.Remove(row);
    }

    public async Task SuppressAsync(Guid contactId, string email, DateTimeOffset occurredAt, CancellationToken ct)
    {
        var row = await db.NewsletterMemberships.AsNoTracking().SingleOrDefaultAsync(r => r.ContactId == contactId, ct);
        if (row is null) return;
        await ApplyOptOutAsync(row, email, occurredAt, ct);
        await db.SaveChangesAsync(ct);
    }

    private async Task ApplyOptOutAsync(NewsletterMembership row, string email, DateTimeOffset? occurredAt, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == row.AccountId &&
            u.NewsletterPreferenceRevision == row.Revision && u.NewsletterOptIn == true, ct);
        if (user is null || !string.Equals(user.Credentials.Email.Value, email, StringComparison.OrdinalIgnoreCase) ||
            occurredAt?.UtcDateTime < user.NewsletterPreferenceUpdatedAtUtc) return;
        // This rotates the revision: duplicate deliveries cannot change state twice.
        user.SetNewsletterPreference(false, time.GetUtcNow().UtcDateTime);
    }
}
