namespace CoffeePeek.Account.Application.Features.Newsletter;

public sealed record NewsletterPreference(bool Enabled, string Status)
{
    public static NewsletterPreference From(bool? optIn, bool emailConfirmed) => (optIn, emailConfirmed) switch
    {
        (false, _) => new(false, "unsubscribed"),
        (true, true) => new(true, "subscribed"),
        _ => new(true, "pending_confirmation")
    };
}
