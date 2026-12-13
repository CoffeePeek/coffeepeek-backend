namespace CoffeePeek.Account.Application.Features.Newsletter;

public interface INewsletterPreferenceStore
{
    Task<NewsletterPreference> GetAsync(Guid accountId, CancellationToken ct);
    Task<NewsletterPreference> SetAsync(Guid accountId, bool enabled, string expectedRevision, CancellationToken ct);
}
