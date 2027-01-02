namespace CoffeePeek.DeletedAccountCleanup;

/// <summary>Rows that every AccountDeletionRequestedV1 handler in Shops removes or detaches from the account.</summary>
internal static class ShopsPersonalData
{
    // Only columns that no longer hold an unknown id after the event may be listed: that is what makes a repeat find nothing.
    // Loyalty replaces the id with a random one, so cards, coupons and visits of an already cleaned guest look exactly like
    // those of a missed one. Saved request receipts, open invitations and active access exist only before the cleanup.
    public const string Sql = """
        SELECT kind, owner, count(*) FROM (
            SELECT 'favorites' AS kind, "UserId" AS owner FROM "DiscoveryFavorites"
            UNION ALL SELECT 'want to try', "UserId" FROM "WantToTryShops"
            UNION ALL SELECT 'favorite collection snapshots', "OwnerId" FROM "FavoriteCollections"
            UNION ALL SELECT 'collections', "OwnerId" FROM "SavedCollections"
            UNION ALL SELECT 'collection settings', "OwnerId" FROM "SavedCollectionPreferences"
            UNION ALL SELECT 'shelf bags', "UserId" FROM "ShelfBags"
            UNION ALL SELECT 'shelf settings', "OwnerId" FROM "ShelfProfilePreferences"
            UNION ALL SELECT 'attribution', "UserId" FROM "AccountAttributions"
            UNION ALL SELECT 'attribution', "UserId" FROM "AttributionConversionSnapshots"
            UNION ALL SELECT 'attribution', "UserId" FROM "AttributionInstallations"
            UNION ALL SELECT 'attribution', "UserId" FROM "AttributionOutbox"
            UNION ALL SELECT 'attribution', "UserId" FROM "AttributionObservers"
            UNION ALL SELECT 'attribution', "UserId" FROM "AttributionTouches"
            UNION ALL SELECT 'attribution', "OwnerUserId" FROM "AcquisitionShares"
            UNION ALL SELECT 'attribution', "ActorId" FROM "AttributionAudit"
            UNION ALL SELECT 'loyalty', "ActorId" FROM "LoyaltyOperationReceipts"
            UNION ALL SELECT 'loyalty', "RecipientUserId" FROM "LoyaltyStaffInvitations" WHERE "ProtectedToken" <> ''
            UNION ALL SELECT 'loyalty', "UserId" FROM "LoyaltyStaffGrants" WHERE "IsActive"
        ) rows
        WHERE owner IS NOT NULL AND owner <> '00000000-0000-0000-0000-000000000000'
        GROUP BY kind, owner
        """;
}
