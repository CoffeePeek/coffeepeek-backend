namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>Part of the signed value: a code issued for one purpose never works for another.</summary>
public enum LoyaltyCodePurpose : byte
{
    PrintedQr = 1,
    PhoneQr = 2,
    PrintedVisit = 3,
    PhoneVisit = 4,
}
