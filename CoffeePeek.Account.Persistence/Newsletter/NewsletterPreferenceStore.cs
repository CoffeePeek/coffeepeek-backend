using System.Security.Cryptography;
using System.Text;
using CoffeePeek.Account.Application.Features.Newsletter;
using CoffeePeek.Account.Persistence.Configuration;
using CoffeePeek.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Account.Persistence.Newsletter;

public sealed class NewsletterPreferenceStore(AccountDbContext db, TimeProvider time) : INewsletterPreferenceStore
{
    public async Task<NewsletterPreference> GetAsync(Guid accountId, CancellationToken ct)
    {
        var preference = await db.Users.AsNoTracking()
            .Where(u => u.Id == accountId && !u.IsSoftDelete && !u.IsBlocked)
            .Select(u => new { u.NewsletterOptIn, u.NewsletterPreferenceRevision, u.Credentials.EmailConfirmed })
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("User not found.");

        return Build(accountId, preference.NewsletterOptIn, preference.NewsletterPreferenceRevision, preference.EmailConfirmed);
    }

    public async Task<NewsletterPreference> SetAsync(Guid accountId, bool enabled, string expectedRevision, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(
            u => u.Id == accountId && !u.IsSoftDelete && !u.IsBlocked, ct)
            ?? throw new NotFoundException("User not found.");

        var current = Build(accountId, user.NewsletterOptIn, user.NewsletterPreferenceRevision, user.Credentials.EmailConfirmed);
        if (!string.Equals(expectedRevision, current.Revision, StringComparison.Ordinal))
            throw new ConflictException("Newsletter preference changed. Reload before trying again.");

        user.SetNewsletterPreference(enabled, time.GetUtcNow().UtcDateTime);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("Newsletter preference changed. Reload and retry.");
        }

        return Build(accountId, user.NewsletterOptIn, user.NewsletterPreferenceRevision, user.Credentials.EmailConfirmed);
    }

    private static NewsletterPreference Build(Guid accountId, bool? optIn, Guid? revision, bool emailConfirmed)
    {
        // This is a precondition, not authentication. The account ID separates
        // legacy null revisions; UpdateEmail rotates the revision on address change.
        var value = $"coffeepeek:newsletter:v1:{accountId:N}:{revision:N}:{(emailConfirmed ? 1 : 0)}";
        var token = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        return NewsletterPreference.From(optIn, emailConfirmed, token);
    }
}
