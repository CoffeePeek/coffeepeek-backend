namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>What the check-in screen can offer the guest at this café right now.</summary>
public enum LoyaltyVisitStatus
{
    /// <summary>The drink can be confirmed with the returned visit token.</summary>
    Ready = 0,
    ScanRequired = 1,
    CodeExpired = 2,
    PrintedQrOff = 3,
    LimitActive = 4,
    Paused = 5,
}
