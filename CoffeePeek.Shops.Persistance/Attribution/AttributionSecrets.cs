using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using CoffeePeek.Shops.Application.Features.Attribution;
namespace CoffeePeek.Shops.Persistance.Attribution;
/// <summary>Random bearer capabilities are hashed; replay responses and handoff payloads are protected at rest.</summary>
public sealed class AttributionSecrets(IDataProtectionProvider provider)
{
    private readonly IDataProtector replay = provider.CreateProtector("CoffeePeek.Attribution.Idempotency.v1");
    private readonly IDataProtector handoff = provider.CreateProtector("CoffeePeek.Attribution.Handoff.v1");
    public static string Token() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public string ProtectReplay(string value) => replay.Protect(value);
    public string UnprotectReplay(string value)
    {
        try
        {
            return replay.Unprotect(value);
        }
        catch (CryptographicException) { throw new AttributionException("Stored request result is unavailable.", 503, "DEPENDENCY_UNAVAILABLE"); }
    }
    public string ProtectHandoff(string value) => handoff.Protect(value);
    public string UnprotectHandoff(string value)
    {
        try
        {
            return handoff.Unprotect(value);
        }
        catch (CryptographicException) { throw new AttributionException("Invalid download handoff."); }
    }
}
