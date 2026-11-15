using Google.Apis.Auth;

namespace CoffeePeek.Account.Infrastructure.Identity;

public sealed class GoogleIdTokenValidator : IGoogleIdTokenValidator
{
    public Task<GoogleJsonWebSignature.Payload> ValidateAsync(string token,
        GoogleJsonWebSignature.ValidationSettings settings, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // The SDK has no CancellationToken overload. Bound the wait while retaining
        // its signature, issuer, audience, lifetime and certificate-cache checks.
        return GoogleJsonWebSignature.ValidateAsync(token, settings).WaitAsync(TimeSpan.FromSeconds(10), ct);
    }
}
