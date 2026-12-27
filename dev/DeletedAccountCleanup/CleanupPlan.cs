namespace CoffeePeek.DeletedAccountCleanup;

/// <summary>What is left in Shops from accounts that Account no longer has.</summary>
public sealed record CleanupPlan(int Accounts, int ShopsOwners, IReadOnlySet<Guid> Deleted, IReadOnlyDictionary<string, long> Rows)
{
    /// <summary>Why this result cannot be trusted, or null.</summary>
    public string? Refusal =>
        Accounts == 0 ? "The Account database has no users."
        // A wrong, empty or partly restored Account database makes living users look deleted.
        : Deleted.Count > ShopsOwners - Deleted.Count ? "Most people in Shops are unknown to Account. Check that both databases belong together."
        : null;
}
