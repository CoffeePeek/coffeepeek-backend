using System.Security.Cryptography;
using System.Text.Json;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using Microsoft.AspNetCore.DataProtection;
namespace CoffeePeek.Shops.Infrastructure.Loyalty;
public sealed class LoyaltyPageCodec(IDataProtectionProvider provider) : ILoyaltyPageCodec
{
    private readonly IDataProtector protector = provider.CreateProtector("CoffeePeek.Loyalty.Pages.v1");
    public string Encode(LoyaltyPagePosition position) => protector.Protect(JsonSerializer.Serialize(position));
    public LoyaltyPagePosition? Decode(string? cursor, Guid actor, string scope)
    {
        if (cursor is null) return null;
        try
        {
            if (cursor.Length is 0 or > 2048) throw new FormatException();
            var value = JsonSerializer.Deserialize<LoyaltyPagePosition>(protector.Unprotect(cursor));
            if (value is null || value.ActorId != actor || value.Scope != scope || value.CreatedAtUtc.Kind != DateTimeKind.Utc || value.Kind is < 0 or > 1 || value.Id == Guid.Empty)
                throw new FormatException();
            return value;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or JsonException)
        {
            throw new ValidationException("Invalid page cursor.", errorCode: "INVALID_CURSOR");
        }
    }
}
