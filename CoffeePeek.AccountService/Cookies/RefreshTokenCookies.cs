using CoffeePeek.AccountService.Routing;

namespace CoffeePeek.AccountService.Cookies;

/// <summary>Keep browser refresh cookies synchronized for both supported URL casings.</summary>
public static class RefreshTokenCookies
{
    private const string Name = "refreshToken";
    private static readonly string[] Paths = [TokenEndpointPaths.Root, TokenEndpointPaths.LegacyRoot];

    public static void Append(HttpResponse response, string token, DateTime expiresAtUtc)
    {
        foreach (var path in Paths)
        {
            var options = Options(path);
            options.Expires = new DateTimeOffset(expiresAtUtc);
            response.Cookies.Append(Name, token, options);
        }
    }

    public static void Delete(HttpResponse response)
    {
        foreach (var path in Paths)
        {
            // ResponseCookies.Delete deduplicates paths ignoring case, so emit both expirations explicitly.
            var options = Options(path);
            options.Expires = DateTimeOffset.UnixEpoch;
            options.MaxAge = TimeSpan.Zero;
            response.Cookies.Append(Name, string.Empty, options);
        }
    }

    private static CookieOptions Options(string path) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = path
    };
}
