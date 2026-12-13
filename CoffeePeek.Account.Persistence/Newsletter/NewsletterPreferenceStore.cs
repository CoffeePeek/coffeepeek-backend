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
            .Select(u => new { u.NewsletterOptIn, u.Credentials.EmailConfirmed })
            .SingleOrDefaultAsync(ct) ?? throw new NotFoundException("User not found.");

        return NewsletterPreference.From(preference.NewsletterOptIn, preference.EmailConfirmed);
    }

    public async Task<NewsletterPreference> SetAsync(Guid accountId, bool enabled, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(
            u => u.Id == accountId && !u.IsSoftDelete && !u.IsBlocked, ct)
            ?? throw new NotFoundException("User not found.");

        user.SetNewsletterPreference(enabled, time.GetUtcNow().UtcDateTime);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("Newsletter preference changed. Reload and retry.");
        }

        return NewsletterPreference.From(user.NewsletterOptIn, user.Credentials.EmailConfirmed);
    }
}
