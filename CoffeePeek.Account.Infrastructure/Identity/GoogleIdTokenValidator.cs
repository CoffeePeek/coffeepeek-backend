using Google.Apis.Auth;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Newtonsoft.Json;

namespace CoffeePeek.Account.Infrastructure.Identity;

public sealed class GoogleIdTokenValidator(GoogleSigningKeys keys) : IGoogleIdTokenValidator
{
    public async Task<GoogleJsonWebSignature.Payload> ValidateAsync(string token,
        GoogleJsonWebSignature.ValidationSettings settings, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var handler = new JsonWebTokenHandler { MapInboundClaims = false, MaximumTokenSizeInBytes = 10000 };
        if (token.Length > 10000 || !handler.CanReadToken(token)) throw InvalidToken();
        Microsoft.IdentityModel.JsonWebTokens.JsonWebToken jwt;
        GoogleJsonWebSignature.Payload payload;
        try
        {
            jwt = handler.ReadJsonWebToken(token);
            payload = JsonConvert.DeserializeObject<GoogleJsonWebSignature.Payload>(Base64UrlEncoder.Decode(jwt.EncodedPayload))
                ?? throw InvalidToken();
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException or FormatException or SecurityTokenException)
        {
            throw InvalidToken();
        }

        var audiences = settings.Audience?.ToArray() ?? [];
        var now = settings.Clock?.UtcNow ?? DateTime.UtcNow;
        var nowSeconds = new DateTimeOffset(now).ToUnixTimeSeconds();
        // Reject invalid claims before fetching keys. These checks alone do not authenticate the token.
        if (jwt.Alg != SecurityAlgorithms.RsaSha256 || string.IsNullOrWhiteSpace(jwt.Kid) ||
            payload.Issuer is not ("https://accounts.google.com" or "accounts.google.com") ||
            string.IsNullOrWhiteSpace(payload.Subject) || audiences.Length == 0 || !jwt.Audiences.Any() ||
            jwt.Audiences.Except(audiences, StringComparer.Ordinal).Any() ||
            payload.IssuedAtTimeSeconds is null || payload.ExpirationTimeSeconds is null ||
            payload.IssuedAtTimeSeconds > nowSeconds + settings.IssuedAtClockTolerance.TotalSeconds ||
            payload.ExpirationTimeSeconds < nowSeconds - settings.ExpirationTimeClockTolerance.TotalSeconds ||
            (settings.HostedDomain is not null && payload.HostedDomain != settings.HostedDomain))
            throw InvalidToken();

        var signingKeys = await keys.GetAsync(jwt.Kid, ct);
        var result = await handler.ValidateTokenAsync(token, new TokenValidationParameters
        {
            RequireSignedTokens = true, ValidateIssuerSigningKey = true, IssuerSigningKeys = signingKeys,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ValidateIssuer = true, ValidIssuers = ["https://accounts.google.com", "accounts.google.com"],
            ValidateAudience = true, ValidAudiences = audiences, IgnoreTrailingSlashWhenValidatingAudience = false,
            ValidateLifetime = true, RequireExpirationTime = true, ClockSkew = TimeSpan.Zero,
            LogValidationExceptions = false, IncludeTokenOnFailedValidation = false
        }).WaitAsync(ct);
        if (!result.IsValid) throw InvalidToken();
        ct.ThrowIfCancellationRequested();
        return payload;
    }

    private static InvalidJwtException InvalidToken() => new("Invalid Google ID token.");
}
