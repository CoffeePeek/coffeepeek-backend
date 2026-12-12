using System.Security.Cryptography;
using System.Text;
using CoffeePeek.Shops.Application.Features.Loyalty;
using Microsoft.AspNetCore.DataProtection;
namespace CoffeePeek.Shops.Infrastructure.Loyalty;

public sealed class LoyaltyInvitationTokens(IDataProtectionProvider provider) : ILoyaltyInvitationTokens
{
    private readonly IDataProtector protector = provider.CreateProtector("CoffeePeek.Loyalty.StaffInvitation.v1");
    public LoyaltyInvitationSecret Issue()
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        return new(token, Hash(token), protector.Protect(token));
    }
    public string Recover(string protectedToken) => protector.Unprotect(protectedToken);
    public bool Matches(string token, string hash) => token is { Length: 64 } && hash.Length == 64 &&
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(token)), Encoding.ASCII.GetBytes(hash));
    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
