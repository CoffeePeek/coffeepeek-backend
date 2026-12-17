namespace CoffeePeek.Account.Domain.Entities.UserAggregate;

public partial class User
{
    // Null is the recommended/default setting, not a recorded subscription.
    public bool? NewsletterOptIn { get; private set; }
    public DateTime? NewsletterPreferenceUpdatedAtUtc { get; private set; }
    public Guid? NewsletterPreferenceRevision { get; private set; }

    public void SetNewsletterPreference(bool enabled, DateTime utcNow)
    {
        if (utcNow.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Newsletter preference time must be UTC.", nameof(utcNow));

        if (NewsletterOptIn == enabled)
            return;

        NewsletterOptIn = enabled;
        NewsletterPreferenceUpdatedAtUtc = utcNow;
        NewsletterPreferenceRevision = Guid.NewGuid();
    }

    public bool UpdateEmail(string newEmail)
    {
        var normalized = Email.Create(newEmail);
        if (Credentials.Email == normalized)
            return false;
        Credentials.UpdateEmail(normalized.Value);

        // Agreement never automatically follows an address change; a refusal does.
        if (NewsletterOptIn is true)
        {
            NewsletterOptIn = null;
            NewsletterPreferenceUpdatedAtUtc = null;
        }

        // Even a first opt-in racing an address update must reload the account.
        NewsletterPreferenceRevision = Guid.NewGuid();
        return true;
    }
}
