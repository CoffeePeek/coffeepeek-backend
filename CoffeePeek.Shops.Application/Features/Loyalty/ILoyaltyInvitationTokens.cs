namespace CoffeePeek.Shops.Application.Features.Loyalty;
public interface ILoyaltyInvitationTokens
{
    LoyaltyInvitationSecret Issue();
    string Recover(string protectedToken);
    bool Matches(string token, string hash);
}
