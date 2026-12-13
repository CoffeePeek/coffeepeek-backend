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

    public void UpdateEmail(string newEmail)
    {
        var previousEmail = Credentials.Email;
        Credentials.UpdateEmail(newEmail);
        if (Credentials.Email == previousEmail)
            return;

        // Agreement never automatically follows an address change; a refusal does.
        if (NewsletterOptIn is true)
        {
            NewsletterOptIn = null;
            NewsletterPreferenceUpdatedAtUtc = null;
        }

        // Even a first opt-in racing an address update must reload the account.
        NewsletterPreferenceRevision = Guid.NewGuid();
    }
}
