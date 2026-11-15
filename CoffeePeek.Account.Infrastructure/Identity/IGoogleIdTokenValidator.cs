using Google.Apis.Auth;

namespace CoffeePeek.Account.Infrastructure.Identity;

public interface IGoogleIdTokenValidator
{
    Task<GoogleJsonWebSignature.Payload> ValidateAsync(string token,
        GoogleJsonWebSignature.ValidationSettings settings, CancellationToken ct);
}
