using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Shared.Kernel.Exceptions;
using Google.Apis.Auth;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Account.Infrastructure.Identity;

public class GoogleAuthService(
    IOptions<OAuthGoogleOptions> options,
    ILogger<GoogleAuthService> logger,
    IGoogleIdTokenValidator validator) : IGoogleAuthService
{
    private readonly OAuthGoogleOptions _options = options.Value;

    public async Task<GoogleJsonWebSignature.Payload?> ValidateIdTokenAsync(
        string idToken,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(idToken))
        {
            logger.LogDebug("Google ID token is null or empty");
            return null;
        }

        if (string.IsNullOrWhiteSpace(_options.ClientId))
        {
            throw new ServiceUnavailableException("Google sign-in is not configured.");
        }

        var settings = new GoogleJsonWebSignature.ValidationSettings { Audience = [_options.ClientId] };
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(10));
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var payload = await validator.ValidateAsync(idToken, settings, budget.Token);
                cancellationToken.ThrowIfCancellationRequested();
                logger.LogDebug("Google ID token validated successfully");
                return payload;
            }
            catch (InvalidJwtException)
            {
                logger.LogDebug("Invalid Google ID token");
                return null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or TimeoutException or OperationCanceledException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Key downloads actually stop on timeout, so a bounded retry is safe.
                var transient = ex is TimeoutException || ex is HttpRequestException { StatusCode: null or System.Net.HttpStatusCode.RequestTimeout or
                    System.Net.HttpStatusCode.TooManyRequests or >= System.Net.HttpStatusCode.InternalServerError };
                if (attempt >= 3 || !transient || budget.IsCancellationRequested)
                    throw new ServiceUnavailableException("Google sign-in is temporarily unavailable. Please try again.", ex);

                logger.LogWarning("Google certificate request failed on attempt {Attempt}; retrying", attempt);
                await Task.Delay(TimeSpan.FromMilliseconds(200 * attempt), cancellationToken);
            }
        }
    }
}
