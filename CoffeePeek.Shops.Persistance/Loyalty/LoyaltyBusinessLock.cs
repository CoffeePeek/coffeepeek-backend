namespace CoffeePeek.Shops.Persistance.Loyalty;

/// <summary>How the café network's row is held until the transaction ends.</summary>
internal enum LoyaltyBusinessLock
{
    /// <summary>Changes of rules, staff, campaigns and other people's cards.</summary>
    Exclusive,
    /// <summary>Forbids those changes, but lets other holders of the shared lock work.</summary>
    Shared,
    /// <summary>Reading a snapshot.</summary>
    None
}
