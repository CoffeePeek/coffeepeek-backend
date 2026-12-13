namespace CoffeePeek.Account.Application.Features.Newsletter;

public sealed record NewsletterPreference(bool Enabled, string Status, string Revision)
{
    public static NewsletterPreference From(bool? optIn, bool emailConfirmed, string revision) =>
        (optIn, emailConfirmed) switch
        {
            (false, _) => new(false, "unsubscribed", revision),
            (true, true) => new(true, "subscribed", revision),
            (true, false) => new(true, "pending_email_verification", revision),
            _ => new(true, "pending_confirmation", revision)
        };
}
