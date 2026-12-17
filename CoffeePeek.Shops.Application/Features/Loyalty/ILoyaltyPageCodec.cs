namespace CoffeePeek.Shops.Application.Features.Loyalty;
public interface ILoyaltyPageCodec
{
    string Encode(LoyaltyPagePosition position);
    LoyaltyPagePosition? Decode(string? cursor, Guid actor, string scope);
}
